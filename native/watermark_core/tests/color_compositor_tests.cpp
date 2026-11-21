#include <algorithm>
#include <array>
#include <barrier>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <limits>
#include <memory>
#include <optional>
#include <span>
#include <string>
#include <thread>
#include <vector>

#include <lcms2.h>

#include "watermark_core/color_compositor.h"
#include "watermark_core/color_management.h"
#include "watermark_core/decoded_image.h"
#include "watermark_core/image_error.h"
#include "watermark_core/pixel_buffer.h"
#include "watermark_core/png_decoder.h"

namespace {

using watermark::core::ColorCompositeTiming;
using watermark::core::ColorManagedCompositor;
using watermark::core::ColorProfile;
using watermark::core::ColorRenderingIntent;
using watermark::core::ColorTransform;
using watermark::core::DecodedImage;
using watermark::core::DecodeOptions;
using watermark::core::ImageErrorCode;
using watermark::core::ImageFormat;
using watermark::core::PixelBuffer;
using watermark::core::PixelFormat;
using watermark::core::PngDecoder;
using watermark::core::RgbColorProfile;
using watermark::core::SrgbRgbaColor;

constexpr std::byte k_padding_byte{0xA5};

void store_u16(std::span<std::byte> row, std::size_t offset, std::uint16_t value)
{
    std::memcpy(row.data() + offset, &value, sizeof(value));
}

[[nodiscard]] std::uint16_t load_u16(std::span<const std::byte> row, std::size_t offset)
{
    std::uint16_t value = 0;
    std::memcpy(&value, row.data() + offset, sizeof(value));
    return value;
}

[[nodiscard]] PixelBuffer
make_pixels(PixelFormat format, std::size_t width, std::size_t height, std::size_t padding = 0)
{
    const auto  format_info = watermark::core::get_pixel_format_info(format);
    PixelBuffer pixels(width,
                       height,
                       format,
                       (width * static_cast<std::size_t>(format_info.bytes_per_pixel)) + padding);
    for (std::size_t y = 0; y < height; ++y) {
        std::fill(pixels.row(y).begin(), pixels.row(y).end(), k_padding_byte);
    }

    return pixels;
}

void set_rgb8(PixelBuffer &pixels, std::size_t x, std::size_t y, std::array<unsigned char, 3> color)
{
    auto       row    = pixels.row(y);
    const auto offset = x * 3;
    row[offset + 0]   = std::byte{color[0]};
    row[offset + 1]   = std::byte{color[1]};
    row[offset + 2]   = std::byte{color[2]};
}

void set_rgba8(PixelBuffer                 &pixels,
               std::size_t                  x,
               std::size_t                  y,
               std::array<unsigned char, 4> color)
{
    auto       row    = pixels.row(y);
    const auto offset = x * 4;
    row[offset + 0]   = std::byte{color[0]};
    row[offset + 1]   = std::byte{color[1]};
    row[offset + 2]   = std::byte{color[2]};
    row[offset + 3]   = std::byte{color[3]};
}

void set_rgba16(PixelBuffer                 &pixels,
                std::size_t                  x,
                std::size_t                  y,
                std::array<std::uint16_t, 4> color)
{
    auto       row    = pixels.row(y);
    const auto offset = x * 8;
    store_u16(row, offset + 0, color[0]);
    store_u16(row, offset + 2, color[1]);
    store_u16(row, offset + 4, color[2]);
    store_u16(row, offset + 6, color[3]);
}

[[nodiscard]] std::array<unsigned char, 3>
get_rgb8(const PixelBuffer &pixels, std::size_t x, std::size_t y)
{
    const auto row    = pixels.row(y);
    const auto offset = x * 3;
    return std::array<unsigned char, 3>{
        std::to_integer<unsigned char>(row[offset + 0]),
        std::to_integer<unsigned char>(row[offset + 1]),
        std::to_integer<unsigned char>(row[offset + 2]),
    };
}

[[nodiscard]] std::array<unsigned char, 4>
get_rgba8(const PixelBuffer &pixels, std::size_t x, std::size_t y)
{
    const auto row    = pixels.row(y);
    const auto offset = x * 4;
    return std::array<unsigned char, 4>{
        std::to_integer<unsigned char>(row[offset + 0]),
        std::to_integer<unsigned char>(row[offset + 1]),
        std::to_integer<unsigned char>(row[offset + 2]),
        std::to_integer<unsigned char>(row[offset + 3]),
    };
}

[[nodiscard]] bool has_expected_padding(const PixelBuffer &pixels)
{
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        const auto row = pixels.row(y);
        if (!std::all_of(row.begin() + pixels.tight_row_stride(), row.end(), [](std::byte value) {
                return value == k_padding_byte;
            })) {
            return false;
        }
    }

    return true;
}

[[nodiscard]] std::vector<std::byte> copy_effective_pixels(const PixelBuffer &pixels)
{
    std::vector<std::byte> result;
    result.reserve(pixels.tight_row_stride() * pixels.height());
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        const auto row = pixels.row(y);
        result.insert(result.end(),
                      row.begin(),
                      row.begin() + static_cast<std::ptrdiff_t>(pixels.tight_row_stride()));
    }

    return result;
}

[[nodiscard]] std::vector<std::byte> read_binary_file(const std::filesystem::path &path)
{
    std::ifstream input(path, std::ios::binary | std::ios::ate);
    if (!input) {
        return {};
    }

    const auto file_size = input.tellg();
    if (file_size <= 0) {
        return {};
    }

    std::vector<std::byte> data(static_cast<std::size_t>(file_size));
    input.seekg(0, std::ios::beg);
    input.read(reinterpret_cast<char *>(data.data()), static_cast<std::streamsize>(data.size()));
    return input ? data : std::vector<std::byte>{};
}

[[nodiscard]] bool fills_in_linear_light()
{
    auto pixels = make_pixels(PixelFormat::Rgb8, 1, 1);
    set_rgb8(pixels, 0, 0, {0, 0, 0});
    DecodedImage destination(std::move(pixels), ImageFormat::Png);

    const auto result = ColorManagedCompositor::fill_srgb_rectangle(
        destination,
        0,
        0,
        1,
        1,
        SrgbRgbaColor{.red = 255, .green = 255, .blue = 255, .alpha = 128});
    if (!result.succeeded()) {
        return false;
    }

    const auto output = get_rgb8(destination.pixels(), 0, 0);
    return std::all_of(output.begin(), output.end(), [](unsigned char value) {
        return value >= 186 && value <= 190;
    });
}

[[nodiscard]] bool accepts_all_compositor_rendering_intents()
{
    constexpr std::array intents{
        ColorRenderingIntent::Perceptual,
        ColorRenderingIntent::RelativeColorimetric,
        ColorRenderingIntent::Saturation,
        ColorRenderingIntent::AbsoluteColorimetric,
    };
    auto source_pixels = make_pixels(PixelFormat::Rgba8, 1, 1, 3);
    set_rgba8(source_pixels, 0, 0, {255, 255, 255, 128});
    DecodedImage source(std::move(source_pixels), ImageFormat::Png);
    for (const auto intent : intents) {
        auto composite_pixels = make_pixels(PixelFormat::Rgb8, 1, 1, 5);
        auto fill_pixels      = make_pixels(PixelFormat::Rgb8, 1, 1, 5);
        set_rgb8(composite_pixels, 0, 0, {0, 0, 0});
        set_rgb8(fill_pixels, 0, 0, {0, 0, 0});
        DecodedImage composite_destination(std::move(composite_pixels), ImageFormat::Png);
        DecodedImage fill_destination(std::move(fill_pixels), ImageFormat::Png);
        const auto   composite_result =
            ColorManagedCompositor::composite(composite_destination, source, 0, 0, intent);
        const auto fill_result = ColorManagedCompositor::fill_srgb_rectangle(
            fill_destination,
            0,
            0,
            1,
            1,
            SrgbRgbaColor{.red = 255, .green = 255, .blue = 255, .alpha = 128},
            intent);
        if (!composite_result.succeeded() || !fill_result.succeeded()
            || get_rgb8(composite_destination.pixels(), 0, 0)
                   != get_rgb8(fill_destination.pixels(), 0, 0)
            || get_rgb8(fill_destination.pixels(), 0, 0) == std::array<unsigned char, 3>{0, 0, 0}
            || !has_expected_padding(composite_destination.pixels())
            || !has_expected_padding(fill_destination.pixels())) {
            return false;
        }
    }

    return true;
}

[[nodiscard]] bool rejects_invalid_compositor_inputs_before_noop()
{
    DecodedImage destination(make_pixels(PixelFormat::Rgb8, 2, 1, 5), ImageFormat::Png);
    const auto   destination_row = destination.pixels().row(0);
    const std::vector<std::byte> before(destination_row.begin(), destination_row.end());
    DecodedImage                 source(make_pixels(PixelFormat::Rgb8, 2, 1, 5),
                        ImageFormat::Png,
                        ColorProfile{.icc_data = {std::byte{0}}});
    auto                         retained_source = std::move(source.pixels());
    const auto                   invalid_intent  = static_cast<ColorRenderingIntent>(99);
    const auto                   composite_intent =
        ColorManagedCompositor::composite(destination, source, 99, 99, invalid_intent);
    const auto composite_storage  = ColorManagedCompositor::composite(destination, source, 99, 99);
    const auto transparent_intent = ColorManagedCompositor::fill_srgb_rectangle(
        destination, 99, 99, 0, 0, SrgbRgbaColor{.alpha = 0}, invalid_intent);
    DecodedImage empty_destination(make_pixels(PixelFormat::Rgb8, 2, 1), ImageFormat::Png);
    empty_destination.pixels() = PixelBuffer{};
    const auto fill_intent     = ColorManagedCompositor::fill_srgb_rectangle(
        empty_destination, 99, 99, 0, 0, SrgbRgbaColor{.alpha = 0}, invalid_intent);
    const auto fill_storage = ColorManagedCompositor::fill_srgb_rectangle(
        empty_destination, 99, 99, 0, 0, SrgbRgbaColor{.alpha = 0});
    const auto destination_storage =
        ColorManagedCompositor::composite(empty_destination, destination, 99, 99);
    DecodedImage clipped_source(make_pixels(PixelFormat::Rgb8, 1, 1),
                                ImageFormat::Png,
                                ColorProfile{.icc_data = {std::byte{0}}});
    const auto   clipped_profile =
        ColorManagedCompositor::composite(destination, clipped_source, 99, 99);
    return !composite_intent.succeeded()
           && composite_intent.error().code == ImageErrorCode::InvalidInput
           && composite_intent.error().message
                  == "The requested color rendering intent is not supported."
           && !composite_storage.succeeded()
           && composite_storage.error().code == ImageErrorCode::InvalidInput
           && composite_storage.error().message
                  == "The compositor requires valid source and destination pixel storage."
           && !transparent_intent.succeeded()
           && transparent_intent.error().code == ImageErrorCode::InvalidInput
           && transparent_intent.error().message == composite_intent.error().message
           && !fill_intent.succeeded() && fill_intent.error().code == ImageErrorCode::InvalidInput
           && fill_intent.error().message == composite_intent.error().message
           && !fill_storage.succeeded() && fill_storage.error().code == ImageErrorCode::InvalidInput
           && fill_storage.error().message
                  == "The compositor requires valid destination pixel storage."
           && !destination_storage.succeeded()
           && destination_storage.error().code == ImageErrorCode::InvalidInput
           && destination_storage.error().message == composite_storage.error().message
           && clipped_profile.succeeded() && empty_destination.pixels().is_empty()
           && std::equal(before.begin(), before.end(), destination.pixels().row(0).begin())
           && std::equal(before.begin(), before.end(), retained_source.row(0).begin());
}

[[nodiscard]] bool
opaque_full_canvas_fill_matches_generic_path(const std::vector<std::byte> &prophoto_profile_data)
{
    constexpr std::array<PixelFormat, 4> formats{
        PixelFormat::Rgb8,
        PixelFormat::Rgba8,
        PixelFormat::Rgb16,
        PixelFormat::Rgba16,
    };
    constexpr SrgbRgbaColor fill_color{
        .red   = 255,
        .green = 255,
        .blue  = 255,
        .alpha = 255,
    };

    for (const auto format : formats) {
        auto         fast_pixels    = make_pixels(format, 3, 2, 5);
        auto         generic_pixels = make_pixels(format, 5, 4, 5);
        DecodedImage fast(std::move(fast_pixels),
                          ImageFormat::Png,
                          ColorProfile{.icc_data = prophoto_profile_data});
        DecodedImage generic(std::move(generic_pixels),
                             ImageFormat::Png,
                             ColorProfile{.icc_data = prophoto_profile_data});
        const auto   fast_result = ColorManagedCompositor::fill_srgb_rectangle(
            fast, 0, 0, fast.pixels().width(), fast.pixels().height(), fill_color);
        const auto generic_result = ColorManagedCompositor::fill_srgb_rectangle(
            generic, 1, 1, fast.pixels().width(), fast.pixels().height(), fill_color);
        if (!fast_result.succeeded() || !generic_result.succeeded()
            || !has_expected_padding(fast.pixels()) || !has_expected_padding(generic.pixels())) {
            return false;
        }

        const auto bytes_per_pixel = static_cast<std::size_t>(
            watermark::core::get_pixel_format_info(format).bytes_per_pixel);
        for (std::size_t y = 0; y < fast.pixels().height(); ++y) {
            const auto fast_row    = fast.pixels().row(y);
            const auto generic_row = generic.pixels().row(y + 1);
            for (std::size_t x = 0; x < fast.pixels().width(); ++x) {
                const auto fast_offset    = x * bytes_per_pixel;
                const auto generic_offset = (x + 1U) * bytes_per_pixel;
                if (!std::equal(fast_row.begin() + static_cast<std::ptrdiff_t>(fast_offset),
                                fast_row.begin()
                                    + static_cast<std::ptrdiff_t>(fast_offset + bytes_per_pixel),
                                generic_row.begin()
                                    + static_cast<std::ptrdiff_t>(generic_offset))) {
                    return false;
                }
            }
        }
    }

    return true;
}

[[nodiscard]] bool composites_between_profiles_and_preserves_profile(
    const std::vector<std::byte> &prophoto_profile_data)
{
    const auto destination_profile = RgbColorProfile::from_icc_bytes(prophoto_profile_data);
    const auto srgb_profile        = RgbColorProfile::create_srgb();
    if (!destination_profile.succeeded() || !srgb_profile.succeeded()) {
        return false;
    }

    auto source_pixels = make_pixels(PixelFormat::Rgba8, 2, 1, 3);
    set_rgba8(source_pixels, 0, 0, {255, 0, 0, 128});
    set_rgba8(source_pixels, 1, 0, {21, 87, 203, 0});
    DecodedImage source(std::move(source_pixels), ImageFormat::Png);

    auto srgb_baseline = make_pixels(PixelFormat::Rgb8, 2, 1, 3);
    set_rgb8(srgb_baseline, 0, 0, {0, 0, 255});
    set_rgb8(srgb_baseline, 1, 0, {0, 0, 0});
    auto       destination_pixels = make_pixels(PixelFormat::Rgb8, 2, 1, 3);
    const auto to_prophoto        = ColorTransform::create(
        srgb_profile.value(), destination_profile.value(), PixelFormat::Rgb8);
    if (!to_prophoto.succeeded()
        || !to_prophoto.value().apply(srgb_baseline, destination_pixels).succeeded()) {
        return false;
    }

    DecodedImage destination(std::move(destination_pixels),
                             ImageFormat::Png,
                             ColorProfile{.icc_data = prophoto_profile_data});
    const auto   original_profile            = destination.color_profile()->icc_data;
    const auto   original_transparent_target = get_rgb8(destination.pixels(), 1, 0);

    const auto result = ColorManagedCompositor::composite(destination, source, 0, 0);
    if (!result.succeeded() || !destination.color_profile().has_value()
        || destination.color_profile()->icc_data != original_profile
        || get_rgb8(destination.pixels(), 1, 0) != original_transparent_target
        || !has_expected_padding(destination.pixels())) {
        return false;
    }

    PixelBuffer restored_pixels(2, 1, PixelFormat::Rgb8);
    const auto  to_srgb = ColorTransform::create(
        destination_profile.value(), srgb_profile.value(), PixelFormat::Rgb8);
    if (!to_srgb.succeeded()
        || !to_srgb.value().apply(destination.pixels(), restored_pixels).succeeded()) {
        return false;
    }

    const auto restored = get_rgb8(restored_pixels, 0, 0);
    return restored[0] >= 180 && restored[0] <= 194 && restored[1] <= 8 && restored[2] >= 180
           && restored[2] <= 194;
}

[[nodiscard]] bool uses_straight_alpha_and_preserves_transparent_pixels()
{
    auto source_pixels = make_pixels(PixelFormat::Rgba8, 2, 1, 5);
    set_rgba8(source_pixels, 0, 0, {255, 0, 0, 128});
    set_rgba8(source_pixels, 1, 0, {37, 89, 211, 0});
    DecodedImage source(std::move(source_pixels), ImageFormat::Png);

    auto destination_pixels = make_pixels(PixelFormat::Rgba8, 2, 1, 5);
    set_rgba8(destination_pixels, 0, 0, {17, 37, 79, 200});
    set_rgba8(destination_pixels, 1, 0, {81, 35, 17, 95});
    DecodedImage destination(std::move(destination_pixels), ImageFormat::Png);
    const auto   transparent_target = get_rgba8(destination.pixels(), 1, 0);

    const auto result = ColorManagedCompositor::composite(destination, source, 0, 0);
    if (!result.succeeded() || !has_expected_padding(destination.pixels())) {
        return false;
    }

    const auto blended        = get_rgba8(destination.pixels(), 0, 0);
    const auto expected_alpha = static_cast<int>(
        std::lround(((128.0 / 255.0) + ((200.0 / 255.0) * (1.0 - (128.0 / 255.0)))) * 255.0));
    return std::abs(static_cast<int>(blended[3]) - expected_alpha) <= 1 && blended[0] > 17
           && get_rgba8(destination.pixels(), 1, 0) == transparent_target;
}

[[nodiscard]] bool composites_rgba16_without_touching_padding()
{
    auto source_pixels = make_pixels(PixelFormat::Rgba16, 1, 1, 4);
    set_rgba16(source_pixels, 0, 0, {0xFFFF, 0x0000, 0x0000, 0x8000});
    DecodedImage source(std::move(source_pixels), ImageFormat::Png);

    auto destination_pixels = make_pixels(PixelFormat::Rgba16, 1, 1, 4);
    set_rgba16(destination_pixels, 0, 0, {0x0000, 0x0000, 0x0000, 0x8000});
    DecodedImage destination(std::move(destination_pixels), ImageFormat::Png);

    const auto result = ColorManagedCompositor::composite(destination, source, 0, 0);
    if (!result.succeeded() || !has_expected_padding(destination.pixels())) {
        return false;
    }

    const auto row   = destination.pixels().row(0);
    const auto alpha = load_u16(row, 6);
    return alpha > 0x8000 && alpha < 0xFFFF && load_u16(row, 0) != 0;
}

[[nodiscard]] bool clips_layers_and_rejects_self_compositing()
{
    auto source_pixels = make_pixels(PixelFormat::Rgb8, 2, 2);
    for (std::size_t y = 0; y < 2; ++y) {
        for (std::size_t x = 0; x < 2; ++x) {
            set_rgb8(source_pixels, x, y, {255, 0, 0});
        }
    }
    DecodedImage source(std::move(source_pixels), ImageFormat::Png);

    auto destination_pixels = make_pixels(PixelFormat::Rgb8, 3, 2, 3);
    for (std::size_t y = 0; y < 2; ++y) {
        for (std::size_t x = 0; x < 3; ++x) {
            set_rgb8(destination_pixels, x, y, {0, 0, 0});
        }
    }
    DecodedImage destination(std::move(destination_pixels), ImageFormat::Png);

    const auto clipped     = ColorManagedCompositor::composite(destination, source, 2, 1);
    const auto after_clip  = get_rgb8(destination.pixels(), 2, 1);
    const auto before_clip = get_rgb8(destination.pixels(), 1, 1);
    const auto far_left    = ColorManagedCompositor::composite(
        destination, source, std::numeric_limits<std::int64_t>::min(), 0);
    const auto far_right = ColorManagedCompositor::composite(
        destination, source, std::numeric_limits<std::int64_t>::max(), 0);
    const auto self         = ColorManagedCompositor::composite(destination, destination, 0, 0);
    const auto clipped_self = ColorManagedCompositor::composite(
        destination, destination, std::numeric_limits<std::int64_t>::max(), 0);
    return clipped.succeeded() && after_clip[0] > 0
           && before_clip == std::array<unsigned char, 3>{0, 0, 0} && far_left.succeeded()
           && far_right.succeeded() && !self.succeeded()
           && self.error().code == ImageErrorCode::InvalidInput && clipped_self.succeeded()
           && has_expected_padding(destination.pixels());
}

[[nodiscard]] bool
composites_a_real_logo_on_a_prophoto_canvas(const std::filesystem::path  &logo_path,
                                            const std::vector<std::byte> &prophoto_profile_data)
{
    PngDecoder decoder;
    auto       source = decoder.decode(logo_path, DecodeOptions{});
    if (!source.succeeded()) {
        return false;
    }

    const auto source_width  = source.value().pixels().width();
    const auto source_height = source.value().pixels().height();
    if (source_width == 0 || source_height == 0
        || source_width > (std::numeric_limits<std::size_t>::max() - 16)
        || source_height > (std::numeric_limits<std::size_t>::max() - 16)) {
        return false;
    }

    auto destination_pixels =
        make_pixels(PixelFormat::Rgb16, source_width + 16, source_height + 16, 6);
    for (std::size_t y = 0; y < destination_pixels.height(); ++y) {
        for (std::size_t x = 0; x < destination_pixels.width(); ++x) {
            auto       row    = destination_pixels.row(y);
            const auto offset = x * 6;
            store_u16(row, offset + 0, 0x8000);
            store_u16(row, offset + 2, 0x8000);
            store_u16(row, offset + 4, 0x8000);
        }
    }
    DecodedImage destination(std::move(destination_pixels),
                             ImageFormat::Png,
                             ColorProfile{.icc_data = prophoto_profile_data});
    const auto   before = copy_effective_pixels(destination.pixels());

    const auto result = ColorManagedCompositor::composite(destination, source.value(), 8, 8);
    return result.succeeded() && destination.color_profile().has_value()
           && destination.color_profile()->icc_data == prophoto_profile_data
           && copy_effective_pixels(destination.pixels()) != before
           && has_expected_padding(destination.pixels());
}

struct ReferenceXyz {
    float x = 0.0F;
    float y = 0.0F;
    float z = 0.0F;
};

static_assert(sizeof(ReferenceXyz) == 3 * sizeof(float));

struct ReferenceProfileDeleter {
    void operator()(cmsHPROFILE profile) const noexcept
    {
        if (profile != nullptr)
            cmsCloseProfile(profile);
    }
};

struct ReferenceTransformDeleter {
    void operator()(cmsHTRANSFORM transform) const noexcept
    {
        if (transform != nullptr)
            cmsDeleteTransform(transform);
    }
};

using ReferenceProfile   = std::unique_ptr<void, ReferenceProfileDeleter>;
using ReferenceTransform = std::unique_ptr<void, ReferenceTransformDeleter>;

[[nodiscard]] ReferenceProfile reference_profile(const DecodedImage &image)
{
    if (!image.color_profile().has_value())
        return ReferenceProfile(cmsCreate_sRGBProfile());
    const auto &bytes = image.color_profile()->icc_data;
    return ReferenceProfile(
        cmsOpenProfileFromMem(bytes.data(), static_cast<cmsUInt32Number>(bytes.size())));
}

[[nodiscard]] cmsUInt32Number reference_lcms_format(PixelFormat format)
{
    switch (format) {
        case PixelFormat::Rgb8:
            return TYPE_RGB_8;
        case PixelFormat::Rgba8:
            return TYPE_RGBA_8;
        case PixelFormat::Rgb16:
            return TYPE_RGB_16;
        case PixelFormat::Rgba16:
            return TYPE_RGBA_16;
        default:
            return 0;
    }
}

[[nodiscard]] cmsUInt32Number reference_lcms_intent(ColorRenderingIntent intent)
{
    switch (intent) {
        case ColorRenderingIntent::Perceptual:
            return INTENT_PERCEPTUAL;
        case ColorRenderingIntent::RelativeColorimetric:
            return INTENT_RELATIVE_COLORIMETRIC;
        case ColorRenderingIntent::Saturation:
            return INTENT_SATURATION;
        case ColorRenderingIntent::AbsoluteColorimetric:
            return INTENT_ABSOLUTE_COLORIMETRIC;
        default:
            return std::numeric_limits<cmsUInt32Number>::max();
    }
}

[[nodiscard]] std::uint16_t
reference_sample(const PixelBuffer &pixels, std::size_t x, std::size_t y, std::size_t channel)
{
    const auto info   = pixels.format_info();
    const auto offset = x * info.bytes_per_pixel + channel * (info.bits_per_channel / 8);
    return info.bits_per_channel == 16 ? load_u16(pixels.row(y), offset)
                                       : std::to_integer<unsigned char>(pixels.row(y)[offset]);
}

[[nodiscard]] float reference_alpha(const PixelBuffer &pixels, std::size_t x, std::size_t y)
{
    const auto info = pixels.format_info();
    return !info.has_alpha ? 1.0F
                           : static_cast<float>(reference_sample(pixels, x, y, 3))
                                 / (info.bits_per_channel == 16 ? 65535.0F : 255.0F);
}

struct ReferenceClip {
    std::size_t source_x;
    std::size_t source_y;
    std::size_t destination_x;
    std::size_t destination_y;
    std::size_t width;
    std::size_t height;
};

// Test offsets and dimensions are deliberately small. Do not reuse the
// production clipping or alpha classification when defining the oracle.
[[nodiscard]] ReferenceClip reference_clip(const PixelBuffer &source,
                                           const PixelBuffer &destination,
                                           std::int64_t       x,
                                           std::int64_t       y)
{
    const auto left   = std::max<std::int64_t>(0, x);
    const auto top    = std::max<std::int64_t>(0, y);
    const auto right  = std::min(static_cast<std::int64_t>(destination.width()),
                                x + static_cast<std::int64_t>(source.width()));
    const auto bottom = std::min(static_cast<std::int64_t>(destination.height()),
                                 y + static_cast<std::int64_t>(source.height()));
    return ReferenceClip{
        static_cast<std::size_t>(left - x),
        static_cast<std::size_t>(top - y),
        static_cast<std::size_t>(left),
        static_cast<std::size_t>(top),
        static_cast<std::size_t>(std::max<std::int64_t>(0, right - left)),
        static_cast<std::size_t>(std::max<std::int64_t>(0, bottom - top)),
    };
}

// Reproduce the old compositor independently: transform both complete rows to
// XYZ float, blend every visible pixel, transform the complete result back,
// then preserve the original encoded bytes wherever source alpha is zero.
// In particular, this never calls a production row fast path or ColorTransform.
[[nodiscard]] bool reference_composite(DecodedImage        &destination,
                                       const DecodedImage  &source,
                                       std::int64_t         x,
                                       std::int64_t         y,
                                       ColorRenderingIntent intent)
{
    const auto clip = reference_clip(source.pixels(), destination.pixels(), x, y);
    if (clip.width == 0 || clip.height == 0)
        return true;
    const auto             source_profile      = reference_profile(source);
    const auto             destination_profile = reference_profile(destination);
    const ReferenceProfile xyz_profile(cmsCreateXYZProfile());
    if (!source_profile || !destination_profile || !xyz_profile)
        return false;
    const auto               lcms_intent = reference_lcms_intent(intent);
    const ReferenceTransform source_to_xyz(
        cmsCreateTransform(source_profile.get(),
                           reference_lcms_format(source.pixels().format()),
                           xyz_profile.get(),
                           TYPE_XYZ_FLT,
                           lcms_intent,
                           cmsFLAGS_BLACKPOINTCOMPENSATION));
    const ReferenceTransform destination_to_xyz(
        cmsCreateTransform(destination_profile.get(),
                           reference_lcms_format(destination.pixels().format()),
                           xyz_profile.get(),
                           TYPE_XYZ_FLT,
                           lcms_intent,
                           cmsFLAGS_BLACKPOINTCOMPENSATION));
    const ReferenceTransform xyz_to_destination(
        cmsCreateTransform(xyz_profile.get(),
                           TYPE_XYZ_FLT,
                           destination_profile.get(),
                           reference_lcms_format(destination.pixels().format()),
                           lcms_intent,
                           cmsFLAGS_BLACKPOINTCOMPENSATION));
    if (!source_to_xyz || !destination_to_xyz || !xyz_to_destination)
        return false;
    const auto                source_info      = source.pixels().format_info();
    const auto                destination_info = destination.pixels().format_info();
    std::vector<ReferenceXyz> source_colors(clip.width), destination_colors(clip.width),
        output_colors(clip.width);
    std::vector<std::uint16_t> source_samples(clip.width * source_info.channel_count);
    std::vector<std::uint16_t> destination_samples(clip.width * destination_info.channel_count);
    std::vector<std::uint16_t> output_samples(clip.width * destination_info.channel_count);
    std::vector<std::byte>     output(clip.width * destination_info.bytes_per_pixel);
    std::vector<float>         output_alphas(clip.width);
    for (std::size_t row = 0; row < clip.height; ++row) {
        const auto source_row = source.pixels()
                                    .row(clip.source_y + row)
                                    .subspan(clip.source_x * source_info.bytes_per_pixel,
                                             clip.width * source_info.bytes_per_pixel);
        auto destination_row = destination.pixels()
                                   .row(clip.destination_y + row)
                                   .subspan(clip.destination_x * destination_info.bytes_per_pixel,
                                            clip.width * destination_info.bytes_per_pixel);
        const auto transform_to_xyz = [&](cmsHTRANSFORM               transform,
                                          std::span<const std::byte>  input,
                                          bool                        sixteen_bit,
                                          std::vector<std::uint16_t> &aligned,
                                          std::vector<ReferenceXyz>  &colors) {
            const void *data = input.data();
            if (sixteen_bit) {
                std::memcpy(aligned.data(), input.data(), input.size());
                data = aligned.data();
            }
            cmsDoTransform(
                transform, data, colors.data(), static_cast<cmsUInt32Number>(clip.width));
        };
        transform_to_xyz(source_to_xyz.get(),
                         source_row,
                         source_info.bits_per_channel == 16,
                         source_samples,
                         source_colors);
        transform_to_xyz(destination_to_xyz.get(),
                         destination_row,
                         destination_info.bits_per_channel == 16,
                         destination_samples,
                         destination_colors);
        for (std::size_t column = 0; column < clip.width; ++column) {
            const auto source_alpha =
                reference_alpha(source.pixels(), clip.source_x + column, clip.source_y + row);
            if (source_alpha == 0.0F) {
                output_colors[column] = destination_colors[column];
                continue;
            }
            const auto destination_alpha = reference_alpha(
                destination.pixels(), clip.destination_x + column, clip.destination_y + row);
            const auto  output_alpha = source_alpha + (destination_alpha * (1.0F - source_alpha));
            const auto  inverse_source_alpha = 1.0F - source_alpha;
            const auto &foreground           = source_colors[column];
            const auto &background           = destination_colors[column];
            output_colors[column] =
                output_alpha <= std::numeric_limits<float>::epsilon()
                    ? ReferenceXyz{}
                    : ReferenceXyz{
                          ((foreground.x * source_alpha)
                           + (background.x * destination_alpha * inverse_source_alpha))
                              / output_alpha,
                          ((foreground.y * source_alpha)
                           + (background.y * destination_alpha * inverse_source_alpha))
                              / output_alpha,
                          ((foreground.z * source_alpha)
                           + (background.z * destination_alpha * inverse_source_alpha))
                              / output_alpha,
                      };
            output_alphas[column] = output_alpha;
        }
        void *encoded = destination_info.bits_per_channel == 16
                            ? static_cast<void *>(output_samples.data())
                            : static_cast<void *>(output.data());
        cmsDoTransform(xyz_to_destination.get(),
                       output_colors.data(),
                       encoded,
                       static_cast<cmsUInt32Number>(clip.width));
        if (destination_info.bits_per_channel == 16)
            std::memcpy(output.data(), output_samples.data(), output.size());
        for (std::size_t column = 0; column < clip.width; ++column) {
            if (reference_alpha(source.pixels(), clip.source_x + column, clip.source_y + row)
                == 0.0F)
                continue;
            const auto offset = column * destination_info.bytes_per_pixel;
            if (destination_info.has_alpha) {
                const auto alpha =
                    std::lround(std::clamp(output_alphas[column], 0.0F, 1.0F)
                                * (destination_info.bits_per_channel == 16 ? 65535.0F : 255.0F));
                if (destination_info.bits_per_channel == 16)
                    store_u16(output, offset + 6, static_cast<std::uint16_t>(alpha));
                else
                    output[offset + 3] = static_cast<std::byte>(alpha);
            }
            std::copy_n(output.begin() + static_cast<std::ptrdiff_t>(offset),
                        destination_info.bytes_per_pixel,
                        destination_row.begin() + static_cast<std::ptrdiff_t>(offset));
        }
    }
    return true;
}

[[nodiscard]] std::vector<std::byte> copy_storage(const PixelBuffer &pixels)
{
    std::vector<std::byte> result;
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        const auto row = pixels.row(y);
        result.insert(result.end(), row.begin(), row.end());
    }
    return result;
}

[[nodiscard]] DecodedImage
alpha_matrix_image(PixelFormat format, bool source, const std::optional<ColorProfile> &profile)
{
    auto       pixels  = make_pixels(format, source ? 7 : 9, source ? 6 : 8, source ? 11 : 13);
    const auto info    = pixels.format_info();
    const auto maximum = info.bits_per_channel == 16 ? 65535U : 255U;
    const std::array<std::uint32_t, 7> mixed{0, maximum, 1, maximum - 1, maximum / 2, 0, maximum};
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        auto row = pixels.row(y);
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                auto value = static_cast<std::uint16_t>(
                    (x * 1777U + y * 1337U + channel * 7213U + 173U) % (maximum + 1U));
                if (source && channel < 3 && x < 3) {
                    // Exercise the opaque shortcut at black, one encoded unit
                    // above black, and white as well as the varying colors.
                    value = static_cast<std::uint16_t>(x == 0 ? 0 : x == 1 ? 1 : maximum);
                }
                if (channel == 3) {
                    value = static_cast<std::uint16_t>(
                        !source      ? ((x + y) % 3 == 0 ? 0 : (maximum * ((x + y) % 3)) / 2)
                        : y == 0     ? 0
                        : y == 1     ? maximum
                        : y == 2     ? 1
                        : y == 3     ? maximum - 1
                        : y == 4     ? mixed[x]
                        : x % 2 == 0 ? maximum
                                     : 0);
                }
                const auto offset =
                    x * info.bytes_per_pixel + channel * (info.bits_per_channel / 8);
                if (info.bits_per_channel == 16)
                    store_u16(row, offset, value);
                else
                    row[offset] = static_cast<std::byte>(value);
            }
        }
    }
    return DecodedImage(std::move(pixels), ImageFormat::Png, profile);
}

[[nodiscard]] bool row_counts_match(const ColorCompositeTiming &timing,
                                    const DecodedImage         &source,
                                    const DecodedImage         &destination,
                                    std::int64_t                x,
                                    std::int64_t                y)
{
    const auto    clip   = reference_clip(source.pixels(), destination.pixels(), x, y);
    std::uint64_t opaque = 0, transparent = 0, mixed = 0;
    for (std::size_t row = 0; row < clip.height; ++row) {
        bool all_opaque = true, all_transparent = true;
        for (std::size_t column = 0; column < clip.width; ++column) {
            const auto alpha =
                reference_alpha(source.pixels(), clip.source_x + column, clip.source_y + row);
            all_opaque      = all_opaque && alpha == 1.0F;
            all_transparent = all_transparent && alpha == 0.0F;
        }
        if (all_opaque)
            ++opaque;
        else if (all_transparent)
            ++transparent;
        else
            ++mixed;
    }
    return timing.opaque_rows == opaque && timing.transparent_rows == transparent
           && timing.mixed_rows == mixed
           && (mixed != 0
               || (timing.destination_to_xyz_microseconds == 0 && timing.blend_microseconds == 0));
}

[[nodiscard]] bool alpha_row_classification_matches_the_old_xyz_reference(
    const std::vector<std::byte> &prophoto_profile_data)
{
    constexpr std::array formats{
        PixelFormat::Rgb8, PixelFormat::Rgba8, PixelFormat::Rgb16, PixelFormat::Rgba16};
    constexpr std::array<std::array<std::int64_t, 2>, 5> offsets{{
        {1, 1},
        {-2, -1},
        {7, 6},
        {-6, -5},
        {8, 7},
    }};
    constexpr std::array                                 intents{ColorRenderingIntent::Perceptual,
                                 ColorRenderingIntent::RelativeColorimetric,
                                 ColorRenderingIntent::Saturation,
                                 ColorRenderingIntent::AbsoluteColorimetric};
    for (const auto source_format : formats) {
        for (const auto destination_format : formats) {
            for (const auto source_icc : {false, true}) {
                for (const auto destination_icc : {false, true}) {
                    const auto source_profile =
                        source_icc ? std::optional<ColorProfile>(
                                         ColorProfile{.icc_data = prophoto_profile_data})
                                   : std::nullopt;
                    const auto destination_profile =
                        destination_icc ? std::optional<ColorProfile>(
                                              ColorProfile{.icc_data = prophoto_profile_data})
                                        : std::nullopt;
                    const auto source = alpha_matrix_image(source_format, true, source_profile);
                    const auto original_source = copy_storage(source.pixels());
                    for (const auto &offset : offsets) {
                        for (const auto intent : intents) {
                            // The complete matrix uses the application default;
                            // four intents additionally sample the 16-bit alpha path.
                            if (intent != ColorRenderingIntent::RelativeColorimetric
                                && !(source_format == PixelFormat::Rgba16
                                     && destination_format == PixelFormat::Rgba8
                                     && offset == offsets.front()))
                                continue;
                            auto candidate =
                                alpha_matrix_image(destination_format, false, destination_profile);
                            auto reference =
                                alpha_matrix_image(destination_format, false, destination_profile);
                            ColorCompositeTiming timing;
                            const auto           result = ColorManagedCompositor::composite(
                                candidate, source, offset[0], offset[1], intent, &timing);
                            if (!result.succeeded()
                                || !reference_composite(
                                    reference, source, offset[0], offset[1], intent)
                                || copy_storage(candidate.pixels())
                                       != copy_storage(reference.pixels())
                                || copy_storage(source.pixels()) != original_source
                                || candidate.color_profile().has_value() != destination_icc
                                || (destination_icc
                                    && candidate.color_profile()->icc_data != prophoto_profile_data)
                                || !row_counts_match(
                                    timing, source, candidate, offset[0], offset[1])
                                || !has_expected_padding(candidate.pixels())
                                || !has_expected_padding(source.pixels())) {
                                std::fprintf(stderr,
                                             "Alpha row mismatch: source=%u, destination=%u, "
                                             "profiles=%d/%d, offset=%lld/%lld, intent=%u.\n",
                                             static_cast<unsigned>(source_format),
                                             static_cast<unsigned>(destination_format),
                                             source_icc,
                                             destination_icc,
                                             static_cast<long long>(offset[0]),
                                             static_cast<long long>(offset[1]),
                                             static_cast<unsigned>(intent));
                                return false;
                            }
                            if (source_format == PixelFormat::Rgba16
                                && destination_format == PixelFormat::Rgba8
                                && offset == offsets.front()) {
                                auto unmeasured = alpha_matrix_image(
                                    destination_format, false, destination_profile);
                                const auto unmeasured_result = ColorManagedCompositor::composite(
                                    unmeasured, source, offset[0], offset[1], intent);
                                if (!unmeasured_result.succeeded()
                                    || copy_storage(unmeasured.pixels())
                                           != copy_storage(reference.pixels())) {
                                    std::fprintf(stderr,
                                                 "Unmeasured alpha row mismatch: profiles=%d/%d, "
                                                 "intent=%u.\n",
                                                 source_icc,
                                                 destination_icc,
                                                 static_cast<unsigned>(intent));
                                    return false;
                                }
                            }
                        }
                    }
                }
            }
        }
    }
    return true;
}

[[nodiscard]] bool transparent_and_opaque_rows_preserve_validation_and_skip_destination_work(
    const std::vector<std::byte> &prophoto_profile_data)
{
    for (const auto format : {PixelFormat::Rgba8, PixelFormat::Rgba16}) {
        for (const auto opaque : {false, true}) {
            auto source =
                alpha_matrix_image(format, true, ColorProfile{.icc_data = prophoto_profile_data});
            // Crop the first transparent or second opaque row to one column.
            const auto offset_y           = opaque ? -1 : 0;
            auto       destination_pixels = make_pixels(PixelFormat::Rgba16, 1, 1, 9);
            set_rgba16(destination_pixels, 0, 0, {0x1234, 0x5678, 0x9ABC, 0});
            DecodedImage         destination(std::move(destination_pixels), ImageFormat::Png);
            const auto           before = copy_storage(destination.pixels());
            ColorCompositeTiming timing;
            const auto           result =
                ColorManagedCompositor::composite(destination,
                                                  source,
                                                  0,
                                                  offset_y,
                                                  ColorRenderingIntent::RelativeColorimetric,
                                                  &timing);
            if (!result.succeeded() || timing.opaque_rows != (opaque ? 1U : 0U)
                || timing.transparent_rows != (opaque ? 0U : 1U) || timing.mixed_rows != 0
                || timing.destination_to_xyz_microseconds != 0 || timing.blend_microseconds != 0
                || (!opaque
                    && (copy_storage(destination.pixels()) != before
                        || timing.source_to_xyz_microseconds != 0
                        || timing.from_xyz_microseconds != 0 || timing.copy_microseconds != 0)))
                return false;

            for (const auto invalid_source : {false, true}) {
                const auto invalid_profile = ColorProfile{.icc_data = {std::byte{0}}};
                auto       bad_source      = alpha_matrix_image(
                    format,
                    true,
                    invalid_source ? std::optional<ColorProfile>(invalid_profile) : std::nullopt);
                const auto   original_source = copy_storage(bad_source.pixels());
                DecodedImage bad_destination(
                    make_pixels(PixelFormat::Rgba16, 1, 1, 9),
                    ImageFormat::Png,
                    invalid_source ? std::nullopt : std::optional<ColorProfile>(invalid_profile));
                const auto original = copy_storage(bad_destination.pixels());
                timing.opaque_rows = timing.transparent_rows = timing.mixed_rows = 999;
                const auto invalid =
                    ColorManagedCompositor::composite(bad_destination,
                                                      bad_source,
                                                      0,
                                                      offset_y,
                                                      ColorRenderingIntent::RelativeColorimetric,
                                                      &timing);
                if (invalid.succeeded()
                    || invalid.error().code != ImageErrorCode::InvalidColorProfile
                    || copy_storage(bad_destination.pixels()) != original || timing.opaque_rows != 0
                    || copy_storage(bad_source.pixels()) != original_source
                    || timing.transparent_rows != 0 || timing.mixed_rows != 0
                    || timing.transform_create_microseconds != 0
                    || timing.source_to_xyz_microseconds != 0
                    || timing.destination_to_xyz_microseconds != 0)
                    return false;
            }
        }
    }
    return true;
}

[[nodiscard]] DecodedImage large_composite_image(PixelFormat                        format,
                                                 std::size_t                        width,
                                                 std::size_t                        height,
                                                 bool                               source,
                                                 const std::optional<ColorProfile> &profile,
                                                 std::size_t                        seed = 0)
{
    auto       pixels  = make_pixels(format, width, height, source ? 7U : 11U);
    const auto info    = pixels.format_info();
    const auto maximum = info.bits_per_channel == 16 ? 65535U : 255U;
    const std::array<std::uint32_t, 5> alpha_values{0U, maximum, 1U, maximum - 1U, maximum / 2U};
    for (std::size_t y = 0; y < height; ++y) {
        auto row = pixels.row(y);
        for (std::size_t x = 0; x < width; ++x) {
            for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                auto value = static_cast<std::uint16_t>(
                    (x * 1777U + y * 1337U + channel * 7213U + seed * 1877U + 173U)
                    % (maximum + 1U));
                if (channel < 3U && x < 3U) {
                    value = static_cast<std::uint16_t>(x == 0U ? 0U : x == 1U ? 1U : maximum);
                }
                if (channel == 3U) {
                    value = static_cast<std::uint16_t>(
                        !source        ? alpha_values[(x + y + seed) % alpha_values.size()]
                        : y % 8U == 0U ? 0U
                        : y % 8U == 1U ? maximum
                        : y % 8U == 2U ? 1U
                        : y % 8U == 3U ? maximum - 1U
                                       : alpha_values[(x + y + seed) % alpha_values.size()]);
                }
                const auto offset =
                    x * info.bytes_per_pixel + channel * (info.bits_per_channel / 8U);
                if (info.bits_per_channel == 16U)
                    store_u16(row, offset, value);
                else
                    row[offset] = static_cast<std::byte>(value);
            }
        }
    }
    return DecodedImage(std::move(pixels), ImageFormat::Png, profile);
}

// Exercise the actual large-image dispatch without adding a production mode
// switch. The dimensions are above the clipped-pixel threshold, not merely the
// original buffer size. All 16 format pairs run once with distributed profiles
// and intents instead of repeating an expensive full Cartesian product.
[[nodiscard]] bool
large_composites_match_the_old_xyz_reference(const std::vector<std::byte> &profile_data)
{
    constexpr std::array formats{
        PixelFormat::Rgb8, PixelFormat::Rgba8, PixelFormat::Rgb16, PixelFormat::Rgba16};
    constexpr std::array intents{ColorRenderingIntent::Perceptual,
                                 ColorRenderingIntent::RelativeColorimetric,
                                 ColorRenderingIntent::Saturation,
                                 ColorRenderingIntent::AbsoluteColorimetric};
    const auto           expected_workers = std::thread::hardware_concurrency() >= 2U ? 2U : 1U;
    for (std::size_t source_index = 0; source_index < formats.size(); ++source_index) {
        for (std::size_t destination_index = 0; destination_index < formats.size();
             ++destination_index) {
            const auto source_profile =
                source_index % 2U == 0U
                    ? std::nullopt
                    : std::optional<ColorProfile>(ColorProfile{.icc_data = profile_data});
            const auto destination_profile =
                destination_index % 2U == 0U
                    ? std::nullopt
                    : std::optional<ColorProfile>(ColorProfile{.icc_data = profile_data});
            const auto           clipped         = source_index == 3U && destination_index == 2U;
            const auto           offset_x        = clipped ? -6 : 0;
            const auto           offset_y        = clipped ? -8 : 0;
            const auto           source          = large_composite_image(formats[source_index],
                                                      clipped ? 519U : 513U,
                                                      clipped ? 1033U : 1025U,
                                                      true,
                                                      source_profile);
            const auto           original_source = copy_storage(source.pixels());
            auto                 candidate       = large_composite_image(formats[destination_index],
                                                   clipped ? 521U : 513U,
                                                   clipped ? 1031U : 1025U,
                                                   false,
                                                   destination_profile);
            auto                 reference       = large_composite_image(formats[destination_index],
                                                   candidate.pixels().width(),
                                                   candidate.pixels().height(),
                                                   false,
                                                   destination_profile);
            const auto           intent          = intents[destination_index];
            ColorCompositeTiming timing;
            const auto           result = ColorManagedCompositor::composite(
                candidate, source, offset_x, offset_y, intent, &timing);
            if (!result.succeeded()
                || !reference_composite(reference, source, offset_x, offset_y, intent)
                || copy_storage(candidate.pixels()) != copy_storage(reference.pixels())
                || copy_storage(source.pixels()) != original_source
                || candidate.color_profile().has_value() != destination_profile.has_value()
                || (destination_profile && candidate.color_profile()->icc_data != profile_data)
                || !has_expected_padding(candidate.pixels())
                || !has_expected_padding(source.pixels())
                || !row_counts_match(timing, source, candidate, offset_x, offset_y)
                || timing.worker_count != expected_workers
                || timing.source_curve_workers != (source_index == 2U ? expected_workers : 0U)) {
                std::fprintf(stderr,
                             "Large composite mismatch: source=%u, destination=%u, intent=%u, "
                             "clipped=%d, workers=%u/%u, curve_workers=%u.\n",
                             static_cast<unsigned>(formats[source_index]),
                             static_cast<unsigned>(formats[destination_index]),
                             static_cast<unsigned>(intent),
                             clipped,
                             static_cast<unsigned>(timing.worker_count),
                             expected_workers,
                             static_cast<unsigned>(timing.source_curve_workers));
                return false;
            }
            if ((source_index == 2U || source_index == 3U) && destination_index == 0U) {
                auto unmeasured = large_composite_image(formats[destination_index],
                                                        candidate.pixels().width(),
                                                        candidate.pixels().height(),
                                                        false,
                                                        destination_profile);
                if (!ColorManagedCompositor::composite(
                         unmeasured, source, offset_x, offset_y, intent)
                         .succeeded()
                    || copy_storage(unmeasured.pixels()) != copy_storage(reference.pixels())
                    || copy_storage(source.pixels()) != original_source) {
                    std::fprintf(stderr, "Unmeasured large composite mismatch.\n");
                    return false;
                }
            }
        }
    }

    // Cropping a large allocation to one visible pixel must use the serial
    // path, and a fully clipped operation must report no executed worker.
    const auto source = large_composite_image(PixelFormat::Rgba16, 513U, 1025U, true, std::nullopt);
    auto       candidate = alpha_matrix_image(PixelFormat::Rgba8, false, std::nullopt);
    auto       reference = alpha_matrix_image(PixelFormat::Rgba8, false, std::nullopt);
    ColorCompositeTiming timing;
    const auto           result = ColorManagedCompositor::composite(
        candidate, source, 8, 7, ColorRenderingIntent::RelativeColorimetric, &timing);
    if (!result.succeeded() || timing.worker_count != 1U || timing.source_curve_workers != 0U
        || !reference_composite(reference, source, 8, 7, ColorRenderingIntent::RelativeColorimetric)
        || copy_storage(candidate.pixels()) != copy_storage(reference.pixels())
        || !row_counts_match(timing, source, candidate, 8, 7))
        return false;
    const auto original         = copy_storage(candidate.pixels());
    timing.worker_count         = 999U;
    timing.source_curve_workers = 999U;
    return ColorManagedCompositor::composite(
               candidate, source, 9, 8, ColorRenderingIntent::RelativeColorimetric, &timing)
               .succeeded()
           && timing.worker_count == 0U && timing.source_curve_workers == 0U
           && copy_storage(candidate.pixels()) == original;
}

// Start several independent large calls together to exercise contention for
// the process-wide helper budget. The result must not depend on who obtains
// the slot. Do not require observed overlap or a particular fallback count.
[[nodiscard]] bool
concurrent_large_composites_preserve_independent_data(const std::vector<std::byte> &profile_data)
{
    struct Case {
        DecodedImage           source;
        DecodedImage           destination;
        DecodedImage           reference;
        std::vector<std::byte> original_source;
        ColorCompositeTiming   timing;
        bool                   succeeded = false;
    };
    std::vector<Case> cases;
    cases.reserve(3);
    for (std::size_t i = 0; i < 3U; ++i) {
        const auto source_profile =
            i % 2U == 0U ? std::nullopt
                         : std::optional<ColorProfile>(ColorProfile{.icc_data = profile_data});
        const auto destination_profile =
            i % 2U == 0U ? std::optional<ColorProfile>(ColorProfile{.icc_data = profile_data})
                         : std::nullopt;
        auto source =
            large_composite_image(PixelFormat::Rgba16, 513U, 1025U, true, source_profile, i);
        auto destination =
            large_composite_image(PixelFormat::Rgba16, 513U, 1025U, false, destination_profile, i);
        auto reference =
            large_composite_image(PixelFormat::Rgba16, 513U, 1025U, false, destination_profile, i);
        if (!reference_composite(
                reference, source, 0, 0, ColorRenderingIntent::RelativeColorimetric))
            return false;
        auto original_source = copy_storage(source.pixels());
        cases.push_back(Case{std::move(source),
                             std::move(destination),
                             std::move(reference),
                             std::move(original_source),
                             {},
                             false});
    }
    std::barrier             start(4);
    std::vector<std::thread> threads;
    threads.reserve(cases.size());
    for (std::size_t i = 0; i < cases.size(); ++i) {
        threads.emplace_back([&, i] {
            start.arrive_and_wait();
            auto &item = cases[i];
            item.succeeded =
                ColorManagedCompositor::composite(item.destination,
                                                  item.source,
                                                  0,
                                                  0,
                                                  ColorRenderingIntent::RelativeColorimetric,
                                                  &item.timing)
                    .succeeded();
        });
    }
    start.arrive_and_wait();
    for (auto &thread : threads)
        thread.join();
    for (std::size_t i = 0; i < cases.size(); ++i) {
        const auto &item = cases[i];
        if (!item.succeeded || item.timing.worker_count < 1U || item.timing.worker_count > 2U
            || item.timing.source_curve_workers != (i % 2U == 0U ? item.timing.worker_count : 0U)
            || copy_storage(item.destination.pixels()) != copy_storage(item.reference.pixels())
            || copy_storage(item.source.pixels()) != item.original_source
            || item.destination.color_profile().has_value()
                   != item.reference.color_profile().has_value()
            || (item.reference.color_profile()
                && item.destination.color_profile()->icc_data != profile_data)
            || !has_expected_padding(item.source.pixels())
            || !has_expected_padding(item.destination.pixels())
            || !row_counts_match(item.timing, item.source, item.destination, 0, 0)) {
            std::fprintf(stderr,
                         "Concurrent large composite mismatch: case=%zu, workers=%u.\n",
                         i,
                         static_cast<unsigned>(item.timing.worker_count));
            return false;
        }
    }
    return true;
}

} // namespace

int main(int argument_count, char *arguments[])
{
    if (argument_count != 3) {
        return 1;
    }

    const auto prophoto_profile_data = read_binary_file(std::filesystem::u8path(arguments[1]));
    if (prophoto_profile_data.empty()) {
        return 2;
    }

    if (!fills_in_linear_light()) {
        return 3;
    }

    if (!opaque_full_canvas_fill_matches_generic_path(prophoto_profile_data)) {
        return 4;
    }

    if (!composites_between_profiles_and_preserves_profile(prophoto_profile_data)) {
        return 5;
    }

    if (!uses_straight_alpha_and_preserves_transparent_pixels()) {
        return 6;
    }

    if (!composites_rgba16_without_touching_padding()) {
        return 7;
    }

    if (!clips_layers_and_rejects_self_compositing()) {
        return 8;
    }

    if (!composites_a_real_logo_on_a_prophoto_canvas(std::filesystem::u8path(arguments[2]),
                                                     prophoto_profile_data)) {
        return 9;
    }

    if (!accepts_all_compositor_rendering_intents()) {
        return 10;
    }

    if (!rejects_invalid_compositor_inputs_before_noop()) {
        return 11;
    }

    if (!alpha_row_classification_matches_the_old_xyz_reference(prophoto_profile_data)) {
        return 12;
    }
    if (!transparent_and_opaque_rows_preserve_validation_and_skip_destination_work(
            prophoto_profile_data)) {
        return 13;
    }
    if (!large_composites_match_the_old_xyz_reference(prophoto_profile_data)) {
        return 14;
    }
    if (!concurrent_large_composites_preserve_independent_data(prophoto_profile_data)) {
        return 15;
    }

    return 0;
}
