#include "watermark_core/color_compositor.h"
#include "color_lcms_operations.h"
#include "joining_thread.h"
#include "source_curve_transform.h"

#include <algorithm>
#include <array>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <exception>
#include <limits>
#include <memory>
#include <new>
#include <optional>
#include <span>
#include <stdexcept>
#include <string>
#include <thread>
#include <utility>
#include <vector>

#include <lcms2.h>

namespace watermark::core {

namespace {

using detail::has_valid_pixel_storage;
using detail::to_lcms_format;
using detail::to_lcms_intent;

class CompositeStageTimer final {
public:
    explicit CompositeStageTimer(std::uint64_t *elapsed) noexcept
        : _elapsed(elapsed), _started(elapsed != nullptr ? Clock::now() : Clock::time_point{})
    {}

    ~CompositeStageTimer()
    {
        if (_elapsed != nullptr) {
            *_elapsed += static_cast<std::uint64_t>(
                std::chrono::duration_cast<std::chrono::microseconds>(Clock::now() - _started)
                    .count());
        }
    }

private:
    using Clock = std::chrono::steady_clock;
    std::uint64_t    *_elapsed;
    Clock::time_point _started;
};

struct LinearXyz {
    float x = 0.0F;
    float y = 0.0F;
    float z = 0.0F;
};

static_assert(sizeof(LinearXyz) == sizeof(float) * 3);

class ProfileDeleter final {
public:
    void operator()(cmsHPROFILE profile) const noexcept
    {
        if (profile != nullptr) {
            cmsCloseProfile(profile);
        }
    }
};

class TransformDeleter final {
public:
    void operator()(cmsHTRANSFORM transform) const noexcept
    {
        if (transform != nullptr) {
            cmsDeleteTransform(transform);
        }
    }
};

class ContextDeleter final {
public:
    void operator()(void *context) const noexcept
    {
        if (context != nullptr) {
            cmsDeleteContext(static_cast<cmsContext>(context));
        }
    }
};

using ContextPointer   = std::unique_ptr<void, ContextDeleter>;
using ProfilePointer   = std::unique_ptr<void, ProfileDeleter>;
using TransformPointer = std::unique_ptr<void, TransformDeleter>;

[[nodiscard]] ImageResult<void> make_failure(ImageErrorCode code, std::string message)
{
    return ImageResult<void>::failure(ImageError{
        .code    = code,
        .message = std::move(message),
    });
}

[[nodiscard]] float clamp_unit(float value) noexcept
{
    return std::clamp(value, 0.0F, 1.0F);
}

[[nodiscard]] std::uint16_t load_u16(std::span<const std::byte> row, std::size_t offset) noexcept
{
    std::uint16_t value = 0;
    std::memcpy(&value, row.data() + offset, sizeof(value));
    return value;
}

void store_u16(std::span<std::byte> row, std::size_t offset, std::uint16_t value) noexcept
{
    std::memcpy(row.data() + offset, &value, sizeof(value));
}

enum class RowAlphaClass {
    AllOpaque,
    AllTransparent,
    Mixed,
};

[[nodiscard]] RowAlphaClass classify_row_alpha(std::span<const std::byte> row,
                                               std::size_t                pixel_count,
                                               PixelFormatInfo            format) noexcept
{
    if (!format.has_alpha) {
        return RowAlphaClass::AllOpaque;
    }
    if (format.bits_per_channel == 8) {
        const auto first = std::to_integer<std::uint8_t>(row[3]);
        if (first != 0U && first != 255U)
            return RowAlphaClass::Mixed;
        for (std::size_t column = 1; column < pixel_count; ++column) {
            if (std::to_integer<std::uint8_t>(row[column * 4U + 3U]) != first)
                return RowAlphaClass::Mixed;
        }
        return first == 0U ? RowAlphaClass::AllTransparent : RowAlphaClass::AllOpaque;
    }
    const auto first = load_u16(row, 6U);
    if (first != 0U && first != 65535U)
        return RowAlphaClass::Mixed;
    for (std::size_t column = 1; column < pixel_count; ++column) {
        if (load_u16(row, column * 8U + 6U) != first)
            return RowAlphaClass::Mixed;
    }
    return first == 0U ? RowAlphaClass::AllTransparent : RowAlphaClass::AllOpaque;
}

[[nodiscard]] LinearXyz source_over(LinearXyz destination,
                                    float     destination_alpha,
                                    LinearXyz source,
                                    float     source_alpha,
                                    float     output_alpha) noexcept
{
    if (output_alpha <= std::numeric_limits<float>::epsilon()) {
        return LinearXyz{};
    }

    const auto inverse_source_alpha = 1.0F - source_alpha;
    return LinearXyz{
        .x =
            ((source.x * source_alpha) + (destination.x * destination_alpha * inverse_source_alpha))
            / output_alpha,
        .y =
            ((source.y * source_alpha) + (destination.y * destination_alpha * inverse_source_alpha))
            / output_alpha,
        .z =
            ((source.z * source_alpha) + (destination.z * destination_alpha * inverse_source_alpha))
            / output_alpha,
    };
}

[[nodiscard]] bool can_multiply(std::size_t left, std::size_t right) noexcept
{
    return left == 0 || right <= std::numeric_limits<std::size_t>::max() / left;
}

[[nodiscard]] bool has_safe_scratch_layout(std::size_t     pixel_count,
                                           PixelFormatInfo source_format,
                                           PixelFormatInfo destination_format) noexcept
{
    return pixel_count <= std::numeric_limits<cmsUInt32Number>::max()
           && can_multiply(pixel_count, sizeof(LinearXyz))
           && can_multiply(pixel_count, sizeof(float))
           && can_multiply(pixel_count, source_format.channel_count * sizeof(std::uint16_t))
           && can_multiply(pixel_count, destination_format.channel_count * sizeof(std::uint16_t))
           && can_multiply(pixel_count, destination_format.bytes_per_pixel);
}

class RowCompositingScratch final {
public:
    void resize(std::size_t     pixel_count,
                PixelFormatInfo source_format,
                PixelFormatInfo destination_format)
    {
        source_colors.resize(pixel_count);
        destination_colors.resize(pixel_count);
        output_colors.resize(pixel_count);
        output_alphas.resize(pixel_count);
        should_write.resize(pixel_count);
        source_samples.resize(
            source_format.bits_per_channel == 16 ? pixel_count * source_format.channel_count : 0);
        destination_samples.resize(destination_format.bits_per_channel == 16
                                       ? pixel_count * destination_format.channel_count
                                       : 0);
        output_samples.resize(destination_format.bits_per_channel == 16
                                  ? pixel_count * destination_format.channel_count
                                  : 0);
        output_bytes.resize(pixel_count * destination_format.bytes_per_pixel);
    }

    void release() noexcept
    {
        std::vector<LinearXyz> empty_source_colors;
        source_colors.swap(empty_source_colors);
        std::vector<LinearXyz> empty_destination_colors;
        destination_colors.swap(empty_destination_colors);
        std::vector<LinearXyz> empty_output_colors;
        output_colors.swap(empty_output_colors);
        std::vector<float> empty_output_alphas;
        output_alphas.swap(empty_output_alphas);
        std::vector<bool> empty_should_write;
        should_write.swap(empty_should_write);
        std::vector<std::uint16_t> empty_source_samples;
        source_samples.swap(empty_source_samples);
        std::vector<std::uint16_t> empty_destination_samples;
        destination_samples.swap(empty_destination_samples);
        std::vector<std::uint16_t> empty_output_samples;
        output_samples.swap(empty_output_samples);
        std::vector<std::byte> empty_output_bytes;
        output_bytes.swap(empty_output_bytes);
    }

    std::vector<LinearXyz>     source_colors;
    std::vector<LinearXyz>     destination_colors;
    std::vector<LinearXyz>     output_colors;
    std::vector<float>         output_alphas;
    std::vector<bool>          should_write;
    std::vector<std::uint16_t> source_samples;
    std::vector<std::uint16_t> destination_samples;
    std::vector<std::uint16_t> output_samples;
    std::vector<std::byte>     output_bytes;
};

constexpr std::size_t kRowScratchRetentionCapBytes = 4U * 1024U * 1024U;

[[nodiscard]] std::size_t saturated_multiply(std::size_t left, std::size_t right) noexcept
{
    if (!can_multiply(left, right)) {
        return std::numeric_limits<std::size_t>::max();
    }

    return left * right;
}

[[nodiscard]] std::size_t row_scratch_storage_bytes(std::size_t     pixel_count,
                                                    PixelFormatInfo source_format,
                                                    PixelFormatInfo destination_format) noexcept
{
    std::size_t total = 0;
    const auto  add   = [&total](std::size_t value) {
        if (value > std::numeric_limits<std::size_t>::max() - total) {
            total = std::numeric_limits<std::size_t>::max();
            return;
        }

        total += value;
    };
    add(saturated_multiply(pixel_count, sizeof(LinearXyz) * 3U));
    add(saturated_multiply(pixel_count, sizeof(float)));
    add(saturated_multiply(pixel_count, sizeof(bool)));
    add(saturated_multiply(pixel_count, destination_format.bytes_per_pixel));
    if (source_format.bits_per_channel == 16) {
        add(saturated_multiply(pixel_count,
                               static_cast<std::size_t>(source_format.channel_count)
                                   * sizeof(std::uint16_t)));
    }
    if (destination_format.bits_per_channel == 16) {
        add(saturated_multiply(pixel_count,
                               static_cast<std::size_t>(destination_format.channel_count)
                                   * sizeof(std::uint16_t) * 2U));
    }

    return total;
}

[[nodiscard]] std::size_t row_scratch_capacity_bytes(const RowCompositingScratch &scratch) noexcept
{
    std::size_t total = 0;
    const auto  add   = [&total](std::size_t value) {
        if (value > std::numeric_limits<std::size_t>::max() - total) {
            total = std::numeric_limits<std::size_t>::max();
            return;
        }

        total += value;
    };
    add(saturated_multiply(scratch.source_colors.capacity(), sizeof(LinearXyz)));
    add(saturated_multiply(scratch.destination_colors.capacity(), sizeof(LinearXyz)));
    add(saturated_multiply(scratch.output_colors.capacity(), sizeof(LinearXyz)));
    add(saturated_multiply(scratch.output_alphas.capacity(), sizeof(float)));
    add(saturated_multiply(scratch.should_write.capacity(), sizeof(bool)));
    add(saturated_multiply(scratch.source_samples.capacity(), sizeof(std::uint16_t)));
    add(saturated_multiply(scratch.destination_samples.capacity(), sizeof(std::uint16_t)));
    add(saturated_multiply(scratch.output_samples.capacity(), sizeof(std::uint16_t)));
    add(saturated_multiply(scratch.output_bytes.capacity(), sizeof(std::byte)));
    return total;
}

[[nodiscard]] RowCompositingScratch &retained_row_scratch() noexcept
{
    thread_local RowCompositingScratch scratch;
    return scratch;
}

[[nodiscard]] std::int64_t saturating_add_nonnegative(std::int64_t base,
                                                      std::int64_t increment) noexcept
{
    if (base >= 0 && increment > std::numeric_limits<std::int64_t>::max() - base) {
        return std::numeric_limits<std::int64_t>::max();
    }

    return base + increment;
}

[[nodiscard]] std::size_t negative_magnitude_as_size(std::int64_t value) noexcept
{
    const auto magnitude = static_cast<std::uint64_t>(-(value + 1)) + 1U;
    return magnitude > std::numeric_limits<std::size_t>::max()
               ? std::numeric_limits<std::size_t>::max()
               : static_cast<std::size_t>(magnitude);
}

class LinearColorTransforms final {
public:
    LinearColorTransforms(cmsHPROFILE          source_profile,
                          PixelFormat          source_format,
                          cmsHPROFILE          destination_profile,
                          PixelFormat          destination_format,
                          ColorRenderingIntent intent,
                          cmsContext           context                                   = nullptr,
                          bool                 use_source_curves                         = false,
                          std::shared_ptr<const detail::SourceCurveTables> source_tables = {})
    {
        const auto source_lcms_format      = to_lcms_format(source_format);
        const auto destination_lcms_format = to_lcms_format(destination_format);
        const auto lcms_intent             = to_lcms_intent(intent);
        if (!source_lcms_format.has_value() || !destination_lcms_format.has_value()) {
            throw std::invalid_argument(
                "The compositor supports RGB/RGBA 8/16-bit pixel formats only.");
        }

        if (!lcms_intent.has_value()) {
            throw std::invalid_argument("The requested color rendering intent is not supported.");
        }

        if (source_profile == nullptr || destination_profile == nullptr) {
            throw std::invalid_argument(
                "The compositor requires valid source and destination RGB profiles.");
        }

        _xyz_profile.reset(cmsCreateXYZProfileTHR(context));
        if (_xyz_profile == nullptr) {
            throw std::bad_alloc();
        }

        _source_to_xyz.reset(cmsCreateTransformTHR(context,
                                                   source_profile,
                                                   *source_lcms_format,
                                                   _xyz_profile.get(),
                                                   TYPE_XYZ_FLT,
                                                   *lcms_intent,
                                                   cmsFLAGS_BLACKPOINTCOMPENSATION));
        _destination_to_xyz.reset(cmsCreateTransformTHR(context,
                                                        destination_profile,
                                                        *destination_lcms_format,
                                                        _xyz_profile.get(),
                                                        TYPE_XYZ_FLT,
                                                        *lcms_intent,
                                                        cmsFLAGS_BLACKPOINTCOMPENSATION));
        _xyz_to_destination.reset(cmsCreateTransformTHR(context,
                                                        _xyz_profile.get(),
                                                        TYPE_XYZ_FLT,
                                                        destination_profile,
                                                        *destination_lcms_format,
                                                        *lcms_intent,
                                                        cmsFLAGS_BLACKPOINTCOMPENSATION));
        if (_source_to_xyz == nullptr || _destination_to_xyz == nullptr
            || _xyz_to_destination == nullptr) {
            throw std::runtime_error(
                "Little CMS could not create a linear color transform for composition.");
        }
        if (use_source_curves) {
            _source_curve = detail::SourceCurveTransform::create(
                _source_to_xyz.get(), source_format, std::move(source_tables));
        }
    }

    void source_to_xyz_row(std::span<const std::byte> row,
                           std::size_t                pixel_count,
                           PixelFormatInfo            format_info,
                           std::span<LinearXyz>       output,
                           std::span<std::uint16_t>   samples) const noexcept
    {
        if (_source_curve != nullptr) {
            const auto sample_count = pixel_count * format_info.channel_count;
            std::memcpy(samples.data(), row.data(), sample_count * sizeof(std::uint16_t));
            _source_curve->apply<LinearXyz>(samples.first(sample_count), output.first(pixel_count));
            return;
        }
        transform_row_to_xyz(_source_to_xyz.get(), row, pixel_count, format_info, output, samples);
    }

    [[nodiscard]] bool uses_source_curves() const noexcept
    {
        return _source_curve != nullptr;
    }

    [[nodiscard]] std::shared_ptr<const detail::SourceCurveTables>
    source_curve_tables() const noexcept
    {
        return _source_curve != nullptr ? _source_curve->tables() : nullptr;
    }

    void destination_to_xyz_row(std::span<const std::byte> row,
                                std::size_t                pixel_count,
                                PixelFormatInfo            format_info,
                                std::span<LinearXyz>       output,
                                std::span<std::uint16_t>   samples) const noexcept
    {
        transform_row_to_xyz(
            _destination_to_xyz.get(), row, pixel_count, format_info, output, samples);
    }

    [[nodiscard]] LinearXyz srgb_to_xyz(const SrgbRgbaColor &color) const noexcept
    {
        std::array<unsigned char, 3> source{
            color.red,
            color.green,
            color.blue,
        };
        std::array<float, 3> xyz{};
        cmsDoTransform(_srgb_to_xyz.get(), source.data(), xyz.data(), 1);
        return LinearXyz{
            .x = xyz[0],
            .y = xyz[1],
            .z = xyz[2],
        };
    }

    void from_xyz_row(std::span<const LinearXyz> input,
                      std::size_t                pixel_count,
                      PixelFormatInfo            format_info,
                      std::span<std::byte>       output,
                      std::span<std::uint16_t>   samples) const noexcept
    {
        if (format_info.bits_per_channel == 8) {
            cmsDoTransform(_xyz_to_destination.get(),
                           input.data(),
                           output.data(),
                           static_cast<cmsUInt32Number>(pixel_count));
            return;
        }

        cmsDoTransform(_xyz_to_destination.get(),
                       input.data(),
                       samples.data(),
                       static_cast<cmsUInt32Number>(pixel_count));
        std::memcpy(output.data(),
                    samples.data(),
                    pixel_count * static_cast<std::size_t>(format_info.bytes_per_pixel));
    }

    [[nodiscard]] static LinearColorTransforms
    create_for_composite(cmsHPROFILE                                      source_profile,
                         PixelFormat                                      source_format,
                         cmsHPROFILE                                      destination_profile,
                         PixelFormat                                      destination_format,
                         ColorRenderingIntent                             intent,
                         cmsContext                                       context = nullptr,
                         bool                                             use_source_curves = false,
                         std::shared_ptr<const detail::SourceCurveTables> source_tables     = {})
    {
        LinearColorTransforms transforms(source_profile,
                                         source_format,
                                         destination_profile,
                                         destination_format,
                                         intent,
                                         context,
                                         use_source_curves,
                                         std::move(source_tables));
        transforms.initialize_srgb_transform(intent, context);
        return transforms;
    }

private:
    static void transform_row_to_xyz(cmsHTRANSFORM              transform,
                                     std::span<const std::byte> row,
                                     std::size_t                pixel_count,
                                     PixelFormatInfo            format_info,
                                     std::span<LinearXyz>       output,
                                     std::span<std::uint16_t>   samples) noexcept
    {
        if (format_info.bits_per_channel == 8) {
            cmsDoTransform(
                transform, row.data(), output.data(), static_cast<cmsUInt32Number>(pixel_count));
        } else {
            std::memcpy(samples.data(),
                        row.data(),
                        pixel_count * static_cast<std::size_t>(format_info.bytes_per_pixel));
            cmsDoTransform(transform,
                           samples.data(),
                           output.data(),
                           static_cast<cmsUInt32Number>(pixel_count));
        }
    }

    void initialize_srgb_transform(ColorRenderingIntent intent, cmsContext context)
    {
        const auto lcms_intent = to_lcms_intent(intent);
        if (!lcms_intent.has_value()) {
            throw std::invalid_argument("The requested color rendering intent is not supported.");
        }

        ProfilePointer srgb_profile(cmsCreate_sRGBProfileTHR(context));
        if (srgb_profile == nullptr) {
            throw std::bad_alloc();
        }

        _srgb_to_xyz.reset(cmsCreateTransformTHR(context,
                                                 srgb_profile.get(),
                                                 TYPE_RGB_8,
                                                 _xyz_profile.get(),
                                                 TYPE_XYZ_FLT,
                                                 *lcms_intent,
                                                 cmsFLAGS_BLACKPOINTCOMPENSATION));
        if (_srgb_to_xyz == nullptr) {
            throw std::runtime_error("Little CMS could not create the sRGB decoration transform.");
        }
    }

    ProfilePointer                                _xyz_profile;
    TransformPointer                              _source_to_xyz;
    TransformPointer                              _destination_to_xyz;
    TransformPointer                              _xyz_to_destination;
    TransformPointer                              _srgb_to_xyz;
    std::unique_ptr<detail::SourceCurveTransform> _source_curve;
};

struct ClippedRectangle {
    std::size_t destination_x = 0;
    std::size_t destination_y = 0;
    std::size_t source_x      = 0;
    std::size_t source_y      = 0;
    std::size_t width         = 0;
    std::size_t height        = 0;
};

[[nodiscard]] ClippedRectangle clip_to_destination(std::int64_t destination_x,
                                                   std::int64_t destination_y,
                                                   std::size_t  source_width,
                                                   std::size_t  source_height,
                                                   std::size_t  destination_width,
                                                   std::size_t  destination_height) noexcept
{
    const auto destination_width_i64 =
        destination_width > static_cast<std::size_t>(std::numeric_limits<std::int64_t>::max())
            ? std::numeric_limits<std::int64_t>::max()
            : static_cast<std::int64_t>(destination_width);
    const auto destination_height_i64 =
        destination_height > static_cast<std::size_t>(std::numeric_limits<std::int64_t>::max())
            ? std::numeric_limits<std::int64_t>::max()
            : static_cast<std::int64_t>(destination_height);
    const auto source_width_i64 =
        source_width > static_cast<std::size_t>(std::numeric_limits<std::int64_t>::max())
            ? std::numeric_limits<std::int64_t>::max()
            : static_cast<std::int64_t>(source_width);
    const auto source_height_i64 =
        source_height > static_cast<std::size_t>(std::numeric_limits<std::int64_t>::max())
            ? std::numeric_limits<std::int64_t>::max()
            : static_cast<std::int64_t>(source_height);

    const auto source_end_x = saturating_add_nonnegative(destination_x, source_width_i64);
    const auto source_end_y = saturating_add_nonnegative(destination_y, source_height_i64);
    const auto left         = std::max<std::int64_t>(destination_x, 0);
    const auto top          = std::max<std::int64_t>(destination_y, 0);
    const auto right        = std::min(source_end_x, destination_width_i64);
    const auto bottom       = std::min(source_end_y, destination_height_i64);
    if (left >= right || top >= bottom) {
        return ClippedRectangle{};
    }

    return ClippedRectangle{
        .destination_x = static_cast<std::size_t>(left),
        .destination_y = static_cast<std::size_t>(top),
        .source_x      = destination_x < 0 ? negative_magnitude_as_size(destination_x) : 0,
        .source_y      = destination_y < 0 ? negative_magnitude_as_size(destination_y) : 0,
        .width         = static_cast<std::size_t>(right - left),
        .height        = static_cast<std::size_t>(bottom - top),
    };
}

void composite_row(std::span<std::byte>         destination_row,
                   std::span<const std::byte>   source_row,
                   std::size_t                  pixel_count,
                   PixelFormatInfo              destination_format,
                   PixelFormatInfo              source_format,
                   const LinearColorTransforms &transforms,
                   RowCompositingScratch       &scratch,
                   ColorCompositeTiming        *timing) noexcept
{
    const auto source_effective_bytes =
        pixel_count * static_cast<std::size_t>(source_format.bytes_per_pixel);
    const auto destination_effective_bytes =
        pixel_count * static_cast<std::size_t>(destination_format.bytes_per_pixel);
    RowAlphaClass alpha_class;
    {
        const CompositeStageTimer stage(timing != nullptr ? &timing->alpha_scan_microseconds
                                                          : nullptr);
        alpha_class = classify_row_alpha(source_row, pixel_count, source_format);
    }
    if (alpha_class == RowAlphaClass::AllTransparent) {
        if (timing != nullptr)
            ++timing->transparent_rows;
        return;
    }
    if (alpha_class == RowAlphaClass::AllOpaque) {
        if (timing != nullptr)
            ++timing->opaque_rows;
        {
            const CompositeStageTimer stage(timing != nullptr ? &timing->source_to_xyz_microseconds
                                                              : nullptr);
            transforms.source_to_xyz_row(source_row.first(source_effective_bytes),
                                         pixel_count,
                                         source_format,
                                         scratch.source_colors,
                                         scratch.source_samples);
        }
        // For finite XYZ colors, alpha one reduces source-over exactly to the
        // source XYZ. Retain that ICC round trip while omitting destination work.
        {
            const CompositeStageTimer stage(timing != nullptr ? &timing->from_xyz_microseconds
                                                              : nullptr);
            transforms.from_xyz_row(scratch.source_colors,
                                    pixel_count,
                                    destination_format,
                                    destination_row.first(destination_effective_bytes),
                                    scratch.output_samples);
        }
        if (destination_format.has_alpha) {
            const CompositeStageTimer stage(timing != nullptr ? &timing->copy_microseconds
                                                              : nullptr);
            for (std::size_t column = 0; column < pixel_count; ++column) {
                if (destination_format.bits_per_channel == 8)
                    destination_row[column * 4U + 3U] = std::byte{255U};
                else
                    store_u16(destination_row, column * 8U + 6U, 65535U);
            }
        }
        return;
    }
    if (timing != nullptr)
        ++timing->mixed_rows;
    {
        const CompositeStageTimer stage(timing != nullptr ? &timing->copy_microseconds : nullptr);
        std::copy(destination_row.begin(),
                  destination_row.begin()
                      + static_cast<std::ptrdiff_t>(destination_effective_bytes),
                  scratch.output_bytes.begin());
    }
    {
        const CompositeStageTimer stage(timing != nullptr ? &timing->source_to_xyz_microseconds
                                                          : nullptr);
        transforms.source_to_xyz_row(source_row.first(source_effective_bytes),
                                     pixel_count,
                                     source_format,
                                     scratch.source_colors,
                                     scratch.source_samples);
    }
    {
        const CompositeStageTimer stage(timing != nullptr ? &timing->destination_to_xyz_microseconds
                                                          : nullptr);
        transforms.destination_to_xyz_row(destination_row.first(destination_effective_bytes),
                                          pixel_count,
                                          destination_format,
                                          scratch.destination_colors,
                                          scratch.destination_samples);
    }

    {
        const CompositeStageTimer stage(timing != nullptr ? &timing->blend_microseconds : nullptr);
        for (std::size_t column = 0; column < pixel_count; ++column) {
            const auto source_offset =
                column * static_cast<std::size_t>(source_format.bytes_per_pixel);
            const auto destination_offset =
                column * static_cast<std::size_t>(destination_format.bytes_per_pixel);
            const auto source_alpha =
                source_format.has_alpha
                    ? (source_format.bits_per_channel == 8
                           ? static_cast<float>(
                                 std::to_integer<unsigned char>(source_row[source_offset + 3]))
                                 / 255.0F
                           : static_cast<float>(load_u16(source_row, source_offset + 6)) / 65535.0F)
                    : 1.0F;
            scratch.should_write[column] = source_alpha > 0.0F;
            if (!scratch.should_write[column]) {
                continue;
            }

            const auto destination_alpha =
                destination_format.has_alpha
                    ? (destination_format.bits_per_channel == 8
                           ? static_cast<float>(std::to_integer<unsigned char>(
                                 destination_row[destination_offset + 3]))
                                 / 255.0F
                           : static_cast<float>(load_u16(destination_row, destination_offset + 6))
                                 / 65535.0F)
                    : 1.0F;
            const auto output_alpha = source_alpha + (destination_alpha * (1.0F - source_alpha));
            scratch.output_colors[column] = source_over(scratch.destination_colors[column],
                                                        destination_alpha,
                                                        scratch.source_colors[column],
                                                        source_alpha,
                                                        output_alpha);
            scratch.output_alphas[column] = output_alpha;
        }

        for (std::size_t column = 0; column < pixel_count; ++column) {
            if (!scratch.should_write[column]) {
                scratch.output_colors[column] = scratch.destination_colors[column];
            }
        }
    }

    auto output = std::span<std::byte>(scratch.output_bytes);
    {
        const CompositeStageTimer stage(timing != nullptr ? &timing->from_xyz_microseconds
                                                          : nullptr);
        transforms.from_xyz_row(
            scratch.output_colors, pixel_count, destination_format, output, scratch.output_samples);
    }

    const CompositeStageTimer copy_stage(timing != nullptr ? &timing->copy_microseconds : nullptr);
    for (std::size_t column = 0; column < pixel_count; ++column) {
        const auto destination_offset =
            column * static_cast<std::size_t>(destination_format.bytes_per_pixel);
        if (!scratch.should_write[column]) {
            continue;
        }

        if (!destination_format.has_alpha) {
            continue;
        }

        if (destination_format.bits_per_channel == 8) {
            output[destination_offset + 3] = std::byte{
                static_cast<unsigned char>(
                    std::lround(clamp_unit(scratch.output_alphas[column]) * 255.0F)),
            };
        } else {
            store_u16(output,
                      destination_offset + 6,
                      static_cast<std::uint16_t>(
                          std::lround(clamp_unit(scratch.output_alphas[column]) * 65535.0F)));
        }
    }

    for (std::size_t column = 0; column < pixel_count; ++column) {
        if (!scratch.should_write[column]) {
            continue;
        }

        const auto destination_offset =
            column * static_cast<std::size_t>(destination_format.bytes_per_pixel);
        std::copy_n(output.begin() + static_cast<std::ptrdiff_t>(destination_offset),
                    destination_format.bytes_per_pixel,
                    destination_row.begin() + static_cast<std::ptrdiff_t>(destination_offset));
    }
}

// Only one additional compositor thread may be active in this renderer. Other
// existing callers remain independent and fall back to their serial path.
constexpr std::size_t kParallelCompositeMinPixels = 512U * 1024U;
constexpr std::size_t kSourceCurveMinPixels       = 512U * 1024U;
std::atomic_flag      additional_worker_busy      = ATOMIC_FLAG_INIT;

class AdditionalWorkerLease final {
public:
    explicit AdditionalWorkerLease(bool eligible) noexcept
        : _acquired(eligible && !additional_worker_busy.test_and_set(std::memory_order_acquire))
    {}

    ~AdditionalWorkerLease()
    {
        if (_acquired)
            additional_worker_busy.clear(std::memory_order_release);
    }

    AdditionalWorkerLease(const AdditionalWorkerLease &)            = delete;
    AdditionalWorkerLease &operator=(const AdditionalWorkerLease &) = delete;

    [[nodiscard]] bool acquired() const noexcept
    {
        return _acquired;
    }

private:
    bool _acquired;
};

struct ParallelRowResources {
    // Reverse destruction keeps the context alive through all LCMS cleanup.
    ContextPointer                       context;
    ProfilePointer                       source_profile;
    ProfilePointer                       destination_profile;
    std::optional<LinearColorTransforms> transforms;
    RowCompositingScratch                scratch;
};

[[nodiscard]] ProfilePointer open_worker_profile(const DecodedImage &image, cmsContext context)
{
    // Do not reopen serialized generated sRGB: quantizing its tags on save can
    // change low bits compared with the original fresh default profile handle.
    ProfilePointer profile(
        image.color_profile().has_value()
            ? cmsOpenProfileFromMemTHR(
                  context,
                  image.color_profile()->icc_data.data(),
                  static_cast<cmsUInt32Number>(image.color_profile()->icc_data.size()))
            : cmsCreate_sRGBProfileTHR(context));
    if (profile == nullptr) {
        throw std::runtime_error("Little CMS could not create the independent worker profile.");
    }
    return profile;
}

void composite_rows(PixelBuffer                 &destination,
                    const PixelBuffer           &source,
                    const ClippedRectangle      &clipped,
                    const LinearColorTransforms &transforms,
                    RowCompositingScratch       &scratch,
                    ColorCompositeTiming        *timing,
                    std::size_t                  begin,
                    std::size_t                  end)
{
    const auto source_format      = source.format_info();
    const auto destination_format = destination.format_info();
    const auto source_offset =
        clipped.source_x * static_cast<std::size_t>(source_format.bytes_per_pixel);
    const auto destination_offset =
        clipped.destination_x * static_cast<std::size_t>(destination_format.bytes_per_pixel);
    for (auto row = begin; row < end; ++row) {
        composite_row(destination.row(clipped.destination_y + row).subspan(destination_offset),
                      source.row(clipped.source_y + row).subspan(source_offset),
                      clipped.width,
                      destination_format,
                      source_format,
                      transforms,
                      scratch,
                      timing);
    }
}

void accumulate_row_timing(ColorCompositeTiming       &destination,
                           const ColorCompositeTiming &source) noexcept
{
    destination.alpha_scan_microseconds += source.alpha_scan_microseconds;
    destination.source_to_xyz_microseconds += source.source_to_xyz_microseconds;
    destination.destination_to_xyz_microseconds += source.destination_to_xyz_microseconds;
    destination.blend_microseconds += source.blend_microseconds;
    destination.from_xyz_microseconds += source.from_xyz_microseconds;
    destination.copy_microseconds += source.copy_microseconds;
    destination.opaque_rows += source.opaque_rows;
    destination.transparent_rows += source.transparent_rows;
    destination.mixed_rows += source.mixed_rows;
}

[[nodiscard]] bool try_parallel_composite_rows(DecodedImage                &destination,
                                               const DecodedImage          &source,
                                               const ClippedRectangle      &clipped,
                                               const LinearColorTransforms &caller_transforms,
                                               RowCompositingScratch       &caller_scratch,
                                               ColorRenderingIntent         intent,
                                               ColorCompositeTiming        *timing)
{
    static const bool           supports_parallel = std::thread::hardware_concurrency() >= 2U;
    const AdditionalWorkerLease lease(
        supports_parallel && clipped.height >= 2U
        && saturated_multiply(clipped.width, clipped.height) >= kParallelCompositeMinPixels
        && row_scratch_storage_bytes(
               clipped.width, source.pixels().format_info(), destination.pixels().format_info())
               <= kRowScratchRetentionCapBytes);
    if (!lease.acquired())
        return false;

    std::unique_ptr<ParallelRowResources> helper;
    ColorCompositeTiming                  helper_timing;
    std::exception_ptr                    helper_error;
    const auto                            midpoint = clipped.height / 2U;
    std::optional<detail::JoiningThread>  worker;
    try {
        helper = std::make_unique<ParallelRowResources>();
        {
            const CompositeStageTimer stage(
                timing != nullptr ? &timing->profile_resolve_microseconds : nullptr);
            helper->context.reset(cmsCreateContext(nullptr, nullptr));
            if (helper->context == nullptr)
                throw std::bad_alloc();
            const auto context          = static_cast<cmsContext>(helper->context.get());
            helper->source_profile      = open_worker_profile(source, context);
            helper->destination_profile = open_worker_profile(destination, context);
        }
        {
            const CompositeStageTimer stage(
                timing != nullptr ? &timing->transform_create_microseconds : nullptr);
            helper->transforms.emplace(LinearColorTransforms::create_for_composite(
                helper->source_profile.get(),
                source.pixels().format(),
                helper->destination_profile.get(),
                destination.pixels().format(),
                intent,
                static_cast<cmsContext>(helper->context.get()),
                caller_transforms.uses_source_curves(),
                caller_transforms.source_curve_tables()));
        }
        helper->scratch.resize(
            clipped.width, source.pixels().format_info(), destination.pixels().format_info());
        // All potentially failing preparation completes before either side
        // writes pixels. Thread creation failure can therefore safely fall back.
        worker.emplace([&] {
            try {
                composite_rows(destination.pixels(),
                               source.pixels(),
                               clipped,
                               *helper->transforms,
                               helper->scratch,
                               timing != nullptr ? &helper_timing : nullptr,
                               midpoint,
                               clipped.height);
            } catch (...) {
                helper_error = std::current_exception();
            }
        });
    } catch (const std::exception &) {
        return false;
    }

    if (timing != nullptr) {
        timing->worker_count = 2;
        timing->source_curve_workers += helper->transforms->uses_source_curves() ? 1U : 0U;
    }
    composite_rows(destination.pixels(),
                   source.pixels(),
                   clipped,
                   caller_transforms,
                   caller_scratch,
                   timing,
                   0,
                   midpoint);
    worker->join();
    // Never retry a range after drawing has begun: mixed alpha would blend twice.
    if (helper_error != nullptr)
        std::rethrow_exception(helper_error);
    if (timing != nullptr)
        accumulate_row_timing(*timing, helper_timing);
    return true;
}

void fill_rgb8_row(std::span<std::byte>            row,
                   std::size_t                     pixel_count,
                   const std::array<std::byte, 8> &pixel) noexcept
{
    for (std::size_t column = 0; column < pixel_count; ++column) {
        const auto offset = column * 3U;
        row[offset]       = pixel[0];
        row[offset + 1U]  = pixel[1];
        row[offset + 2U]  = pixel[2];
    }
}

void fill_rgba8_row(std::span<std::byte>            row,
                    std::size_t                     pixel_count,
                    const std::array<std::byte, 8> &pixel) noexcept
{
    for (std::size_t column = 0; column < pixel_count; ++column) {
        const auto offset = column * 4U;
        row[offset]       = pixel[0];
        row[offset + 1U]  = pixel[1];
        row[offset + 2U]  = pixel[2];
        row[offset + 3U]  = pixel[3];
    }
}

void fill_rgb16_row(std::span<std::byte>            row,
                    std::size_t                     pixel_count,
                    const std::array<std::byte, 8> &pixel) noexcept
{
    for (std::size_t column = 0; column < pixel_count; ++column) {
        const auto offset = column * 6U;
        row[offset]       = pixel[0];
        row[offset + 1U]  = pixel[1];
        row[offset + 2U]  = pixel[2];
        row[offset + 3U]  = pixel[3];
        row[offset + 4U]  = pixel[4];
        row[offset + 5U]  = pixel[5];
    }
}

void fill_rgba16_row(std::span<std::byte>            row,
                     std::size_t                     pixel_count,
                     const std::array<std::byte, 8> &pixel) noexcept
{
    for (std::size_t column = 0; column < pixel_count; ++column) {
        const auto offset = column * 8U;
        row[offset]       = pixel[0];
        row[offset + 1U]  = pixel[1];
        row[offset + 2U]  = pixel[2];
        row[offset + 3U]  = pixel[3];
        row[offset + 4U]  = pixel[4];
        row[offset + 5U]  = pixel[5];
        row[offset + 6U]  = pixel[6];
        row[offset + 7U]  = pixel[7];
    }
}

[[nodiscard]] ImageResult<void> fill_opaque_srgb_rectangle(DecodedImage           &destination,
                                                           const ClippedRectangle &clipped,
                                                           SrgbRgbaColor           color,
                                                           ColorRenderingIntent    intent,
                                                           cmsHPROFILE destination_profile_handle)
{
    auto      &destination_pixels = destination.pixels();
    const auto destination_format = destination_pixels.format_info();
    try {
        const auto transforms =
            LinearColorTransforms::create_for_composite(destination_profile_handle,
                                                        destination_pixels.format(),
                                                        destination_profile_handle,
                                                        destination_pixels.format(),
                                                        intent);
        const std::array<LinearXyz, 1> source_color{transforms.srgb_to_xyz(color)};
        std::array<std::byte, 8>       fill_pixel{};
        std::array<std::uint16_t, 4>   fill_samples{};
        transforms.from_xyz_row(
            source_color,
            1,
            destination_format,
            std::span<std::byte>(fill_pixel).first(destination_format.bytes_per_pixel),
            std::span<std::uint16_t>(fill_samples).first(destination_format.channel_count));
        if (destination_format.has_alpha) {
            if (destination_format.bits_per_channel == 8) {
                fill_pixel[3] = std::byte{255};
            } else {
                store_u16(std::span<std::byte>(fill_pixel), 6, 65535U);
            }
        }

        const auto effective_row_bytes =
            clipped.width * static_cast<std::size_t>(destination_format.bytes_per_pixel);
        for (std::size_t row_index = 0; row_index < clipped.height; ++row_index) {
            auto row = destination_pixels.row(clipped.destination_y + row_index);
            auto target =
                row.subspan(clipped.destination_x
                                * static_cast<std::size_t>(destination_format.bytes_per_pixel),
                            effective_row_bytes);
            switch (destination_pixels.format()) {
                case PixelFormat::Rgb8:
                    fill_rgb8_row(target, clipped.width, fill_pixel);
                    break;
                case PixelFormat::Rgba8:
                    fill_rgba8_row(target, clipped.width, fill_pixel);
                    break;
                case PixelFormat::Rgb16:
                    fill_rgb16_row(target, clipped.width, fill_pixel);
                    break;
                case PixelFormat::Rgba16:
                    fill_rgba16_row(target, clipped.width, fill_pixel);
                    break;
                default:
                    return make_failure(
                        ImageErrorCode::UnsupportedPixelFormat,
                        "Opaque rectangle filling requires RGB/RGBA 8/16-bit destination pixels.");
            }
        }

        return ImageResult<void>::success();
    } catch (const std::bad_alloc &) {
        return make_failure(ImageErrorCode::CompositeFailed,
                            "Not enough memory to create the opaque rectangle color transform.");
    } catch (const std::invalid_argument &exception) {
        return make_failure(ImageErrorCode::InvalidColorProfile, exception.what());
    } catch (const std::exception &exception) {
        return make_failure(ImageErrorCode::CompositeFailed,
                            std::string("Opaque rectangle fill failed: ") + exception.what());
    }
}

} // namespace

ImageResult<void> ColorManagedCompositor::composite(DecodedImage         &destination,
                                                    const DecodedImage   &source,
                                                    std::int64_t          destination_x,
                                                    std::int64_t          destination_y,
                                                    ColorRenderingIntent  intent,
                                                    ColorCompositeTiming *timing)
{
    if (timing != nullptr) {
        *timing = {};
    }
    if (!to_lcms_intent(intent).has_value()) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "The requested color rendering intent is not supported.");
    }

    auto       &destination_pixels = destination.pixels();
    const auto &source_pixels      = source.pixels();
    if (!has_valid_pixel_storage(destination_pixels) || !has_valid_pixel_storage(source_pixels)) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "The compositor requires valid source and destination pixel storage.");
    }

    const auto clipped = clip_to_destination(destination_x,
                                             destination_y,
                                             source_pixels.width(),
                                             source_pixels.height(),
                                             destination_pixels.width(),
                                             destination_pixels.height());
    if (clipped.width == 0 || clipped.height == 0) {
        return ImageResult<void>::success();
    }

    if (std::addressof(destination) == std::addressof(source)) {
        return make_failure(
            ImageErrorCode::InvalidInput,
            "Compositing an image onto itself requires an explicit snapshot layer.");
    }

    const auto destination_profile = [&] {
        const CompositeStageTimer stage(timing != nullptr ? &timing->profile_resolve_microseconds
                                                          : nullptr);
        return resolve_image_color_profile(destination);
    }();
    if (!destination_profile.succeeded()) {
        return make_failure(destination_profile.error().code, destination_profile.error().message);
    }

    const auto source_profile = [&] {
        const CompositeStageTimer stage(timing != nullptr ? &timing->profile_resolve_microseconds
                                                          : nullptr);
        return resolve_image_color_profile(source);
    }();
    if (!source_profile.succeeded()) {
        return make_failure(source_profile.error().code, source_profile.error().message);
    }

    const auto source_format      = source_pixels.format_info();
    const auto destination_format = destination_pixels.format_info();
    if (!has_safe_scratch_layout(clipped.width, source_format, destination_format)) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "The compositing row is too wide for its temporary color buffers.");
    }

    try {
        const auto transforms = [&] {
            const CompositeStageTimer stage(
                timing != nullptr ? &timing->transform_create_microseconds : nullptr);
            return LinearColorTransforms::create_for_composite(
                static_cast<cmsHPROFILE>(source_profile.value().native_handle()),
                source_pixels.format(),
                static_cast<cmsHPROFILE>(destination_profile.value().native_handle()),
                destination_pixels.format(),
                intent,
                nullptr,
                source_format.bits_per_channel == 16U
                    && saturated_multiply(clipped.width, clipped.height) >= kSourceCurveMinPixels);
        }();
        const auto draw_rows = [&](RowCompositingScratch &scratch) {
            if (timing != nullptr) {
                timing->worker_count         = 1;
                timing->source_curve_workers = transforms.uses_source_curves() ? 1U : 0U;
            }
            if (!try_parallel_composite_rows(
                    destination, source, clipped, transforms, scratch, intent, timing)) {
                composite_rows(destination_pixels,
                               source_pixels,
                               clipped,
                               transforms,
                               scratch,
                               timing,
                               0,
                               clipped.height);
            }
        };
        if (row_scratch_storage_bytes(clipped.width, source_format, destination_format)
            <= kRowScratchRetentionCapBytes) {
            auto &scratch = retained_row_scratch();
            if (row_scratch_capacity_bytes(scratch) > kRowScratchRetentionCapBytes) {
                scratch.release();
            }
            scratch.resize(clipped.width, source_format, destination_format);
            draw_rows(scratch);
            if (row_scratch_capacity_bytes(scratch) > kRowScratchRetentionCapBytes) {
                scratch.release();
            }
        } else {
            auto &retained_scratch = retained_row_scratch();
            retained_scratch.release();
            RowCompositingScratch scratch;
            scratch.resize(clipped.width, source_format, destination_format);
            draw_rows(scratch);
        }

        return ImageResult<void>::success();
    } catch (const std::bad_alloc &) {
        return make_failure(
            ImageErrorCode::CompositeFailed,
            "Not enough memory to create the color-managed compositing transforms.");
    } catch (const std::invalid_argument &exception) {
        return make_failure(ImageErrorCode::InvalidColorProfile, exception.what());
    } catch (const std::exception &exception) {
        return make_failure(ImageErrorCode::CompositeFailed,
                            std::string("Color-managed compositing failed: ") + exception.what());
    }
}

ImageResult<void> ColorManagedCompositor::fill_srgb_rectangle(DecodedImage        &destination,
                                                              std::int64_t         destination_x,
                                                              std::int64_t         destination_y,
                                                              std::size_t          width,
                                                              std::size_t          height,
                                                              SrgbRgbaColor        color,
                                                              ColorRenderingIntent intent)
{
    if (!to_lcms_intent(intent).has_value()) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "The requested color rendering intent is not supported.");
    }

    auto &destination_pixels = destination.pixels();
    if (!has_valid_pixel_storage(destination_pixels)) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "The compositor requires valid destination pixel storage.");
    }

    const auto clipped = clip_to_destination(destination_x,
                                             destination_y,
                                             width,
                                             height,
                                             destination_pixels.width(),
                                             destination_pixels.height());
    if (clipped.width == 0 || clipped.height == 0 || color.alpha == 0) {
        return ImageResult<void>::success();
    }

    // A fully opaque colour replaces destination pixels exactly. Convert the
    // source colour once and write the clipped rows without reading them.
    if (color.alpha == 255) {
        const auto destination_profile = resolve_image_color_profile(destination);
        if (!destination_profile.succeeded()) {
            return make_failure(destination_profile.error().code,
                                destination_profile.error().message);
        }

        return fill_opaque_srgb_rectangle(
            destination,
            clipped,
            color,
            intent,
            static_cast<cmsHPROFILE>(destination_profile.value().native_handle()));
    }

    const auto destination_profile = resolve_image_color_profile(destination);
    if (!destination_profile.succeeded()) {
        return make_failure(destination_profile.error().code, destination_profile.error().message);
    }

    const auto destination_format = destination_pixels.format_info();
    if (!has_safe_scratch_layout(clipped.width, destination_format, destination_format)) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "The compositing row is too wide for its temporary color buffers.");
    }

    try {
        const auto transforms = LinearColorTransforms::create_for_composite(
            static_cast<cmsHPROFILE>(destination_profile.value().native_handle()),
            destination_pixels.format(),
            static_cast<cmsHPROFILE>(destination_profile.value().native_handle()),
            destination_pixels.format(),
            intent);
        const auto source_color = transforms.srgb_to_xyz(color);
        const auto source_alpha = static_cast<float>(color.alpha) / 255.0F;
        const auto fill_rows    = [&](RowCompositingScratch &scratch) {
            for (std::size_t row = 0; row < clipped.height; ++row) {
                auto       destination_row = destination_pixels.row(clipped.destination_y + row);
                const auto destination_offset =
                    clipped.destination_x
                    * static_cast<std::size_t>(destination_format.bytes_per_pixel);
                const auto destination_effective_bytes =
                    clipped.width * static_cast<std::size_t>(destination_format.bytes_per_pixel);
                std::copy(destination_row.begin() + static_cast<std::ptrdiff_t>(destination_offset),
                          destination_row.begin()
                              + static_cast<std::ptrdiff_t>(destination_offset
                                                            + destination_effective_bytes),
                          scratch.output_bytes.begin());
                transforms.destination_to_xyz_row(
                    destination_row.subspan(destination_offset, destination_effective_bytes),
                    clipped.width,
                    destination_format,
                    scratch.destination_colors,
                    scratch.destination_samples);
                for (std::size_t column = 0; column < clipped.width; ++column) {
                    const auto destination_byte_offset =
                        column * static_cast<std::size_t>(destination_format.bytes_per_pixel);
                    const auto destination_alpha =
                        destination_format.has_alpha
                               ? (destination_format.bits_per_channel == 8
                                      ? static_cast<float>(std::to_integer<unsigned char>(
                                         destination_row[destination_offset
                                                         + destination_byte_offset + 3]))
                                         / 255.0F
                                      : static_cast<float>(
                                         load_u16(destination_row,
                                                  destination_offset + destination_byte_offset + 6))
                                         / 65535.0F)
                               : 1.0F;
                    const auto output_alpha =
                        source_alpha + (destination_alpha * (1.0F - source_alpha));
                    scratch.output_colors[column] = source_over(scratch.destination_colors[column],
                                                                destination_alpha,
                                                                source_color,
                                                                source_alpha,
                                                                output_alpha);
                    scratch.output_alphas[column] = output_alpha;
                    scratch.should_write[column]  = true;
                }

                auto output = std::span<std::byte>(scratch.output_bytes);
                transforms.from_xyz_row(scratch.output_colors,
                                        clipped.width,
                                        destination_format,
                                        output,
                                        scratch.output_samples);
                for (std::size_t column = 0; column < clipped.width; ++column) {
                    if (!scratch.should_write[column]) {
                        continue;
                    }

                    if (!destination_format.has_alpha) {
                        continue;
                    }

                    const auto destination_byte_offset =
                        column * static_cast<std::size_t>(destination_format.bytes_per_pixel);
                    if (destination_format.bits_per_channel == 8) {
                        output[destination_byte_offset + 3] = std::byte{
                            static_cast<unsigned char>(
                                std::lround(clamp_unit(scratch.output_alphas[column]) * 255.0F)),
                        };
                    } else {
                        store_u16(output,
                                  destination_byte_offset + 6,
                                  static_cast<std::uint16_t>(std::lround(
                                      clamp_unit(scratch.output_alphas[column]) * 65535.0F)));
                    }
                }

                std::copy(output.begin(),
                          output.begin() + static_cast<std::ptrdiff_t>(destination_effective_bytes),
                          destination_row.begin()
                              + static_cast<std::ptrdiff_t>(destination_offset));
            }
        };
        if (row_scratch_storage_bytes(clipped.width, destination_format, destination_format)
            <= kRowScratchRetentionCapBytes) {
            auto &scratch = retained_row_scratch();
            if (row_scratch_capacity_bytes(scratch) > kRowScratchRetentionCapBytes) {
                scratch.release();
            }
            scratch.resize(clipped.width, destination_format, destination_format);
            fill_rows(scratch);
            if (row_scratch_capacity_bytes(scratch) > kRowScratchRetentionCapBytes) {
                scratch.release();
            }
        } else {
            auto &retained_scratch = retained_row_scratch();
            retained_scratch.release();
            RowCompositingScratch scratch;
            scratch.resize(clipped.width, destination_format, destination_format);
            fill_rows(scratch);
        }

        return ImageResult<void>::success();
    } catch (const std::bad_alloc &) {
        return make_failure(ImageErrorCode::CompositeFailed,
                            "Not enough memory to create the color-managed fill transforms.");
    } catch (const std::invalid_argument &exception) {
        return make_failure(ImageErrorCode::InvalidColorProfile, exception.what());
    } catch (const std::exception &exception) {
        return make_failure(ImageErrorCode::CompositeFailed,
                            std::string("Color-managed fill failed: ") + exception.what());
    }
}

} // namespace watermark::core
