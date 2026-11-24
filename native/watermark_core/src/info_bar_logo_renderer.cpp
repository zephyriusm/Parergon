#include "watermark_core/info_bar_logo_renderer.h"

#include <algorithm>
#include <array>
#include <bit>
#include <chrono>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <exception>
#include <filesystem>
#include <fstream>
#include <functional>
#include <iomanip>
#include <iterator>
#include <limits>
#include <list>
#include <locale>
#include <memory>
#include <mutex>
#include <new>
#include <optional>
#include <span>
#include <sstream>
#include <string>
#include <unordered_map>
#include <utility>

#include <lunasvg.h>

#include "pixel_sample_operations.h"
#include "watermark_core/color_compositor.h"
#include "watermark_core/color_management.h"
#include "watermark_core/jpeg_decoder.h"
#include "watermark_core/pixel_buffer.h"
#include "watermark_core/png_decoder.h"

#include "rounded_int64_conversion.h"

namespace watermark::core {
namespace {

using detail::try_ceil_to_int64;
using detail::try_floor_to_int64;
using detail::try_round_to_int64;

using detail::read_channel;
using detail::write_channel;

using SteadyClock = std::chrono::steady_clock;

constexpr std::size_t kLogoCacheMaximumBytes   = 64U * 1024U * 1024U;
constexpr std::size_t kLogoCacheMaximumEntries = 128U;
// 为紧贴 viewBox 的矢量 Logo 提供 1px 透明抗锯齿保护圈，避免边缘采样被硬截断。
constexpr std::size_t kSvgAntiAliasPad = 1U;

// Stroke width in the parameter frame's 57 x 41 SVG coordinate system.
// Edit this value and rebuild; 1.0 preserves the original frame thickness.

struct LogoCacheKey {
    std::string      resource_path;
    NativeLogoFormat format                = NativeLogoFormat::Png;
    std::size_t      target_width          = 0;
    std::size_t      target_height         = 0;
    std::uint64_t    intrinsic_width_bits  = 0;
    std::uint64_t    intrinsic_height_bits = 0;

    [[nodiscard]] bool operator==(const LogoCacheKey &other) const noexcept
    {
        return resource_path == other.resource_path && format == other.format
               && target_width == other.target_width && target_height == other.target_height
               && intrinsic_width_bits == other.intrinsic_width_bits
               && intrinsic_height_bits == other.intrinsic_height_bits;
    }
};

struct LogoCacheKeyHash final {
    [[nodiscard]] std::size_t operator()(const LogoCacheKey &key) const noexcept
    {
        std::size_t hash    = std::hash<std::string>{}(key.resource_path);
        const auto  combine = [&hash](std::size_t value) {
            hash ^= value + static_cast<std::size_t>(0x9e3779b9U) + (hash << 6U) + (hash >> 2U);
        };
        combine(std::hash<std::uint8_t>{}(static_cast<std::uint8_t>(key.format)));
        combine(std::hash<std::size_t>{}(key.target_width));
        combine(std::hash<std::size_t>{}(key.target_height));
        combine(std::hash<std::uint64_t>{}(key.intrinsic_width_bits));
        combine(std::hash<std::uint64_t>{}(key.intrinsic_height_bits));
        return hash;
    }
};

using CachedLogo = std::shared_ptr<const DecodedImage>;

struct MonochromeLogoAnalysis {
    bool                  can_tint = false;
    std::optional<double> opaque_background;
};

struct LogoCacheLookup {
    std::optional<CachedLogo> image;
    MonochromeLogoAnalysis    analysis;
    std::uint64_t             generation = 0;
};

struct LogoCacheEntry {
    LogoCacheKey           key;
    CachedLogo             image;
    MonochromeLogoAnalysis analysis;
    std::size_t            storage_bytes = 0;
};

class LogoRasterCache final {
public:
    [[nodiscard]] LogoCacheLookup find(const LogoCacheKey &key)
    {
        std::lock_guard lock(_mutex);
        const auto      found = _index.find(key);
        if (found == _index.end()) {
            return LogoCacheLookup{
                .image      = std::nullopt,
                .generation = _generation,
            };
        }

        _entries.splice(_entries.begin(), _entries, found->second);
        return LogoCacheLookup{
            .image      = found->second->image,
            .analysis   = found->second->analysis,
            .generation = _generation,
        };
    }

    void insert(LogoCacheKey           key,
                CachedLogo             image,
                MonochromeLogoAnalysis analysis,
                std::size_t            storage_bytes,
                std::uint64_t          generation) noexcept
    {
        if (image == nullptr || storage_bytes > kLogoCacheMaximumBytes) {
            return;
        }

        try {
            std::lock_guard lock(_mutex);
            if (generation != _generation) {
                return;
            }

            const auto found = _index.find(key);
            if (found != _index.end()) {
                _storage_bytes -= found->second->storage_bytes;
                _entries.erase(found->second);
                _index.erase(found);
            }

            _entries.push_front(LogoCacheEntry{
                .key           = std::move(key),
                .image         = std::move(image),
                .analysis      = analysis,
                .storage_bytes = storage_bytes,
            });
            try {
                _index.emplace(_entries.front().key, _entries.begin());
            } catch (...) {
                _entries.pop_front();
                throw;
            }
            _storage_bytes += storage_bytes;
            trim_locked();
        } catch (...) {
            // Cache insertion is an optimization; a full cache must not make
            // an otherwise valid Logo render fail.
        }
    }

    void invalidate() noexcept
    {
        std::lock_guard lock(_mutex);
        _index.clear();
        _entries.clear();
        _storage_bytes = 0;
        ++_generation;
    }

private:
    void trim_locked() noexcept
    {
        while (_entries.size() > kLogoCacheMaximumEntries
               || _storage_bytes > kLogoCacheMaximumBytes) {
            auto last = std::prev(_entries.end());
            _storage_bytes -= last->storage_bytes;
            _index.erase(last->key);
            _entries.pop_back();
        }
    }

    std::mutex                _mutex;
    std::list<LogoCacheEntry> _entries;
    std::unordered_map<LogoCacheKey, std::list<LogoCacheEntry>::iterator, LogoCacheKeyHash> _index;
    std::size_t   _storage_bytes = 0;
    std::uint64_t _generation    = 0;
};

[[nodiscard]] LogoRasterCache &logo_raster_cache() noexcept
{
    static LogoRasterCache cache;
    return cache;
}

[[nodiscard]] std::uint64_t
elapsed_microseconds(SteadyClock::time_point started,
                     SteadyClock::time_point completed = SteadyClock::now()) noexcept
{
    return static_cast<std::uint64_t>(
        std::chrono::duration_cast<std::chrono::microseconds>(completed - started).count());
}

[[nodiscard]] ImageResult<void> make_failure(ImageErrorCode code, std::string message)
{
    return ImageResult<void>::failure(ImageError{
        .code    = code,
        .message = std::move(message),
    });
}

template <typename TValue>
[[nodiscard]] ImageResult<TValue> make_value_failure(ImageErrorCode code, std::string message)
{
    return ImageResult<TValue>::failure(ImageError{
        .code    = code,
        .message = std::move(message),
    });
}

[[nodiscard]] bool has_valid_pixel_storage(const PixelBuffer &pixels) noexcept
{
    if (pixels.is_empty() || pixels.width() == 0 || pixels.height() == 0) {
        return false;
    }

    const auto format = pixels.format_info();
    if (format.bytes_per_pixel == 0
        || pixels.width() > std::numeric_limits<std::size_t>::max()
                                / static_cast<std::size_t>(format.bytes_per_pixel)) {
        return false;
    }

    const auto required_stride = pixels.width() * static_cast<std::size_t>(format.bytes_per_pixel);
    return pixels.row_stride() >= required_stride
           && pixels.height() <= std::numeric_limits<std::size_t>::max() / pixels.row_stride()
           && pixels.size_bytes() == pixels.height() * pixels.row_stride();
}

[[nodiscard]] LogoCacheKey make_logo_cache_key(const NativeResolvedLogo &logo,
                                               std::size_t               target_width,
                                               std::size_t               target_height)
{
    return LogoCacheKey{
        .resource_path         = logo.resource_path,
        .format                = logo.format,
        .target_width          = target_width,
        .target_height         = target_height,
        .intrinsic_width_bits  = std::bit_cast<std::uint64_t>(logo.intrinsic_size.width_px),
        .intrinsic_height_bits = std::bit_cast<std::uint64_t>(logo.intrinsic_size.height_px),
    };
}

[[nodiscard]] std::size_t cached_logo_storage_bytes(const DecodedImage &image) noexcept
{
    std::size_t total = image.pixels().size_bytes();
    const auto  add   = [&total](std::size_t value) {
        if (value > std::numeric_limits<std::size_t>::max() - total) {
            total = std::numeric_limits<std::size_t>::max();
            return;
        }

        total += value;
    };
    if (image.color_profile().has_value()) {
        add(image.color_profile()->icc_data.size());
    }
    for (const auto &block : image.metadata().blocks) {
        add(block.data.size());
    }

    return total;
}

struct RasterBounds {
    std::int64_t x      = 0;
    std::int64_t y      = 0;
    std::size_t  width  = 0;
    std::size_t  height = 0;
};

[[nodiscard]] ImageResult<RasterBounds> resolve_raster_bounds(const NativeContentPixelRect &bounds)
{
    std::int64_t x      = 0;
    std::int64_t y      = 0;
    std::int64_t width  = 0;
    std::int64_t height = 0;
    if (!try_round_to_int64(bounds.x, x) || !try_round_to_int64(bounds.y, y)
        || !try_round_to_int64(bounds.width, width) || !try_round_to_int64(bounds.height, height)
        || width <= 0 || height <= 0) {
        return make_value_failure<RasterBounds>(
            ImageErrorCode::InvalidInput,
            "Logo bounds cannot be converted to a positive physical rectangle.");
    }

    if (static_cast<std::uint64_t>(width) > std::numeric_limits<std::size_t>::max()
        || static_cast<std::uint64_t>(height) > std::numeric_limits<std::size_t>::max()
        || width > std::numeric_limits<int>::max() / 4 - static_cast<std::int64_t>(kSvgAntiAliasPad * 2U)
        || height > std::numeric_limits<int>::max() - static_cast<std::int64_t>(kSvgAntiAliasPad * 2U)) {
        return make_value_failure<RasterBounds>(ImageErrorCode::InvalidInput,
                                                "Logo bounds exceed supported raster dimensions.");
    }

    // 尺寸就近取整后以物理几何中心对齐，确保小数边界落入外扩裁切范围内。
    const auto centered_x = bounds.x + (bounds.width - static_cast<double>(width)) * 0.5;
    const auto centered_y = bounds.y + (bounds.height - static_cast<double>(height)) * 0.5;
    if (!try_round_to_int64(centered_x, x) || !try_round_to_int64(centered_y, y)) {
        return make_value_failure<RasterBounds>(
            ImageErrorCode::InvalidInput,
            "Logo bounds cannot be converted to a positive physical rectangle.");
    }

    return ImageResult<RasterBounds>::success(RasterBounds{
        .x      = x,
        .y      = y,
        .width  = static_cast<std::size_t>(width),
        .height = static_cast<std::size_t>(height),
    });
}

[[nodiscard]] bool approximately_equal(double left, double right) noexcept
{
    const auto tolerance = std::max(0.01, std::abs(right) * 0.0001);
    return std::abs(left - right) <= tolerance;
}

[[nodiscard]] std::filesystem::path path_from_utf8(const std::string &value)
{
    return std::filesystem::path(std::u8string(value.begin(), value.end()));
}

[[nodiscard]] ImageResult<std::string> read_svg_file(const std::filesystem::path &path)
{
    std::ifstream input(path, std::ios::binary | std::ios::ate);
    if (!input) {
        return make_value_failure<std::string>(ImageErrorCode::ReadFailed,
                                               "Could not open SVG Logo resource for reading.");
    }

    const auto end = input.tellg();
    if (end <= 0 || static_cast<std::uintmax_t>(end) > std::numeric_limits<std::size_t>::max()) {
        return make_value_failure<std::string>(
            ImageErrorCode::InvalidImageData,
            "SVG Logo resource is empty or exceeds supported memory limits.");
    }

    std::string contents(static_cast<std::size_t>(end), '\0');
    input.seekg(0, std::ios::beg);
    input.read(contents.data(), static_cast<std::streamsize>(contents.size()));
    if (!input) {
        return make_value_failure<std::string>(ImageErrorCode::ReadFailed,
                                               "Could not read SVG Logo resource.");
    }

    return ImageResult<std::string>::success(std::move(contents));
}

[[nodiscard]] ImageResult<DecodedImage>
rasterize_svg(const NativeResolvedLogo &logo,
              std::size_t               target_width,
              std::size_t               target_height,
              std::size_t               padding = 0U)
{
    if (padding > (std::numeric_limits<std::size_t>::max() - target_width) / 2U
        || padding > (std::numeric_limits<std::size_t>::max() - target_height) / 2U) {
        return make_value_failure<DecodedImage>(ImageErrorCode::InvalidInput,
                                                "Logo bounds exceed supported raster dimensions.");
    }
    const auto bitmap_width  = target_width + (padding * 2U);
    const auto bitmap_height = target_height + (padding * 2U);
    if (bitmap_width == 0U || bitmap_height == 0U
        || bitmap_width > static_cast<std::size_t>(std::numeric_limits<int>::max() / 4)
        || bitmap_height > static_cast<std::size_t>(std::numeric_limits<int>::max())) {
        return make_value_failure<DecodedImage>(ImageErrorCode::InvalidInput,
                                                "Logo bounds exceed supported raster dimensions.");
    }

    const auto source = read_svg_file(path_from_utf8(logo.resource_path));
    if (!source.succeeded()) {
        return ImageResult<DecodedImage>::failure(source.error());
    }

    const auto document =
        lunasvg::Document::loadFromData(source.value().data(), source.value().size());
    if (document == nullptr || !std::isfinite(document->width())
        || !std::isfinite(document->height()) || document->width() <= 0.0F
        || document->height() <= 0.0F) {
        return make_value_failure<DecodedImage>(
            ImageErrorCode::InvalidImageData,
            "SVG Logo resource could not be parsed with positive intrinsic dimensions.");
    }

    if (!approximately_equal(static_cast<double>(document->width()), logo.intrinsic_size.width_px)
        || !approximately_equal(static_cast<double>(document->height()),
                                logo.intrinsic_size.height_px)) {
        return make_value_failure<DecodedImage>(
            ImageErrorCode::InvalidImageData,
            "SVG Logo intrinsic dimensions do not match the Managed LogoRegistry resolution.");
    }

    lunasvg::Bitmap bitmap(static_cast<int>(bitmap_width), static_cast<int>(bitmap_height));
    if (bitmap.isNull() || bitmap.data() == nullptr
        || bitmap.width() != static_cast<int>(bitmap_width)
        || bitmap.height() != static_cast<int>(bitmap_height)
        || bitmap.stride() < static_cast<int>(bitmap_width * 4U)) {
        return make_value_failure<DecodedImage>(
            ImageErrorCode::RasterizationFailed,
            "LunaSVG could not rasterize the Logo at its final bounds.");
    }

    bitmap.clear(0x00000000U);
    const lunasvg::Matrix matrix(static_cast<float>(target_width) / document->width(),
                                 0.0F,
                                 0.0F,
                                 static_cast<float>(target_height) / document->height(),
                                 static_cast<float>(padding),
                                 static_cast<float>(padding));
    document->render(bitmap, matrix);
    bitmap.convertToRGBA();

    PixelBuffer pixels(bitmap_width, bitmap_height, PixelFormat::Rgba8);
    for (std::size_t row_index = 0; row_index < bitmap_height; ++row_index) {
        const auto *source_row =
            bitmap.data() + (row_index * static_cast<std::size_t>(bitmap.stride()));
        std::memcpy(
            pixels.row(row_index).data(), source_row, bitmap_width * static_cast<std::size_t>(4));
    }

    const auto srgb_profile = RgbColorProfile::create_srgb();
    if (!srgb_profile.succeeded()) {
        return ImageResult<DecodedImage>::failure(srgb_profile.error());
    }

    return ImageResult<DecodedImage>::success(
        DecodedImage(std::move(pixels),
                     ImageFormat::Png,
                     ColorProfile{
                         .icc_data = srgb_profile.value().icc_data(),
                     }));
}

[[nodiscard]] ImageResult<DecodedImage> decode_raster_logo(const NativeResolvedLogo &logo)
{
    const auto    path = path_from_utf8(logo.resource_path);
    DecodeOptions options;
    switch (logo.format) {
        case NativeLogoFormat::Png: {
            PngDecoder decoder;
            return decoder.decode(path, options);
        }
        case NativeLogoFormat::Jpeg: {
            JpegDecoder decoder;
            return decoder.decode(path, options);
        }
        case NativeLogoFormat::Svg:
            break;
    }

    return make_value_failure<DecodedImage>(ImageErrorCode::InvalidInput,
                                            "SVG Logos must be rasterized through LunaSVG.");
}

[[nodiscard]] bool
matches_raster_intrinsic_size(const DecodedImage            &image,
                              const NativeLogoIntrinsicSize &intrinsic_size) noexcept
{
    return approximately_equal(static_cast<double>(image.pixels().width()), intrinsic_size.width_px)
           && approximately_equal(static_cast<double>(image.pixels().height()),
                                  intrinsic_size.height_px);
}

[[nodiscard]] ImageResult<DecodedImage>
resize_bilinear(const DecodedImage &image, std::size_t target_width, std::size_t target_height)
{
    if (!has_valid_pixel_storage(image.pixels()) || target_width == 0 || target_height == 0) {
        return make_value_failure<DecodedImage>(
            ImageErrorCode::InvalidInput,
            "Logo resize requires valid source pixels and positive target dimensions.");
    }

    const auto &source_pixels = image.pixels();
    const auto  format        = source_pixels.format_info();
    if ((format.channel_count != 3 && format.channel_count != 4)
        || (format.bits_per_channel != 8 && format.bits_per_channel != 16)) {
        return make_value_failure<DecodedImage>(
            ImageErrorCode::UnsupportedPixelFormat,
            "Logo resize supports only RGB/RGBA 8/16-bit pixel formats.");
    }

    try {
        PixelBuffer resized(target_width, target_height, source_pixels.format());
        const auto  max_sample = format.bits_per_channel == 8 ? 255.0 : 65535.0;
        for (std::size_t y = 0; y < target_height; ++y) {
            const auto source_y =
                ((static_cast<double>(y) + 0.5) * static_cast<double>(source_pixels.height())
                 / static_cast<double>(target_height))
                - 0.5;
            const auto y0_unclamped = static_cast<std::int64_t>(std::floor(source_y));
            const auto y0           = static_cast<std::size_t>(std::clamp<std::int64_t>(
                y0_unclamped, 0, static_cast<std::int64_t>(source_pixels.height() - 1)));
            const auto y1           = std::min(y0 + 1, source_pixels.height() - 1);
            const auto y_weight     = source_y - static_cast<double>(y0_unclamped);
            for (std::size_t x = 0; x < target_width; ++x) {
                const auto source_x =
                    ((static_cast<double>(x) + 0.5) * static_cast<double>(source_pixels.width())
                     / static_cast<double>(target_width))
                    - 0.5;
                const auto x0_unclamped = static_cast<std::int64_t>(std::floor(source_x));
                const auto x0           = static_cast<std::size_t>(std::clamp<std::int64_t>(
                    x0_unclamped, 0, static_cast<std::int64_t>(source_pixels.width() - 1)));
                const auto x1           = std::min(x0 + 1, source_pixels.width() - 1);
                const auto x_weight     = source_x - static_cast<double>(x0_unclamped);

                const auto sample = [&](std::size_t channel) {
                    const auto top =
                        static_cast<double>(read_channel(source_pixels, x0, y0, channel))
                        + (static_cast<double>(read_channel(source_pixels, x1, y0, channel))
                           - static_cast<double>(read_channel(source_pixels, x0, y0, channel)))
                              * x_weight;
                    const auto bottom =
                        static_cast<double>(read_channel(source_pixels, x0, y1, channel))
                        + (static_cast<double>(read_channel(source_pixels, x1, y1, channel))
                           - static_cast<double>(read_channel(source_pixels, x0, y1, channel)))
                              * x_weight;
                    return top + ((bottom - top) * y_weight);
                };

                if (format.has_alpha) {
                    const auto alpha = std::clamp(sample(3), 0.0, max_sample);
                    for (std::size_t channel = 0; channel < 3; ++channel) {
                        const auto premultiplied = [&](std::size_t sample_x, std::size_t sample_y) {
                            return static_cast<double>(
                                       read_channel(source_pixels, sample_x, sample_y, channel))
                                   * static_cast<double>(
                                       read_channel(source_pixels, sample_x, sample_y, 3))
                                   / max_sample;
                        };
                        const auto top =
                            premultiplied(x0, y0)
                            + (premultiplied(x1, y0) - premultiplied(x0, y0)) * x_weight;
                        const auto bottom =
                            premultiplied(x0, y1)
                            + (premultiplied(x1, y1) - premultiplied(x0, y1)) * x_weight;
                        const auto interpolated = top + ((bottom - top) * y_weight);
                        const auto color =
                            alpha > 0.0
                                ? std::clamp(interpolated * max_sample / alpha, 0.0, max_sample)
                                : 0.0;
                        write_channel(
                            resized, x, y, channel, static_cast<std::uint16_t>(std::lround(color)));
                    }
                    write_channel(resized, x, y, 3, static_cast<std::uint16_t>(std::lround(alpha)));
                } else {
                    for (std::size_t channel = 0; channel < 3; ++channel) {
                        write_channel(resized,
                                      x,
                                      y,
                                      channel,
                                      static_cast<std::uint16_t>(std::lround(
                                          std::clamp(sample(channel), 0.0, max_sample))));
                    }
                }
            }
        }

        return ImageResult<DecodedImage>::success(
            DecodedImage(std::move(resized), image.source_format(), image.color_profile()));
    } catch (const std::bad_alloc &) {
        return make_value_failure<DecodedImage>(ImageErrorCode::RasterizationFailed,
                                                "Not enough memory to resize the Logo resource.");
    } catch (const std::exception &exception) {
        return make_value_failure<DecodedImage>(ImageErrorCode::RasterizationFailed,
                                                std::string("Logo resize failed: ")
                                                    + exception.what());
    }
}

enum class LogoResizeFilter : std::uint8_t {
    Bilinear,
    Lanczos3 = 2,
};

[[nodiscard]] std::uint16_t quantize_sample(double value, double max_sample) noexcept
{
    return static_cast<std::uint16_t>(std::lround(std::clamp(value, 0.0, max_sample)));
}

[[nodiscard]] double sinc_normalized(double value) noexcept
{
    if (std::abs(value) < 1e-12) {
        return 1.0;
    }

    constexpr double pi     = 3.14159265358979323846;
    const auto       scaled = pi * value;
    return std::sin(scaled) / scaled;
}

// Resamples one axis with the same pixel-center convention as resize_bilinear:
//   sample = (target + 0.5) * source / target - 0.5
// Bilinear keeps the legacy two-tap interpolation.
// Lanczos3 uses a windowed-sinc reconstruction kernel whose support scales
// with the downsample ratio, giving a sharp anti-aliased edge with slight
// ringing on high-contrast edges.
template <typename TReadValue>
[[nodiscard]] double resample_1d(TReadValue       read_value,
                                 std::size_t      source_length,
                                 std::size_t      target_length,
                                 std::size_t      target_index,
                                 LogoResizeFilter filter)
{
    const auto ratio  = static_cast<double>(source_length) / static_cast<double>(target_length);
    const auto sample = (static_cast<double>(target_index) + 0.5) * ratio - 0.5;

    if (filter == LogoResizeFilter::Bilinear) {
        const auto floor_unclamped = static_cast<std::int64_t>(std::floor(sample));
        const auto index0          = static_cast<std::size_t>(std::clamp<std::int64_t>(
            floor_unclamped, 0, static_cast<std::int64_t>(source_length - 1)));
        const auto index1          = std::min(index0 + 1, source_length - 1);
        const auto weight          = sample - static_cast<double>(floor_unclamped);
        return read_value(index0) * (1.0 - weight) + read_value(index1) * weight;
    }

    const auto scale        = std::max(1.0, ratio);
    const auto radius       = 3.0 * scale;
    const auto first        = static_cast<std::int64_t>(std::ceil(sample - radius));
    const auto last         = static_cast<std::int64_t>(std::floor(sample + radius));
    double     weighted     = 0.0;
    double     total_weight = 0.0;
    for (auto source_index = first; source_index <= last; ++source_index) {
        const auto index    = static_cast<std::size_t>(std::clamp<std::int64_t>(
            source_index, 0, static_cast<std::int64_t>(source_length - 1)));
        const auto distance = static_cast<double>(source_index) - sample;
        const auto x        = distance / scale;
        const auto weight   = sinc_normalized(x) * sinc_normalized(x / 3.0);
        weighted += read_value(index) * weight;
        total_weight += weight;
    }

    return total_weight > 0.0 ? weighted / total_weight : 0.0;
}

// Converts straight RGB/RGBA 8/16-bit samples into premultiplied 16-bit
// samples. 16-bit intermediates prevent mid-resize quantization to 8-bit.
[[nodiscard]] ImageResult<PixelBuffer> promote_to_premultiplied_16(const PixelBuffer &source)
{
    const auto info = source.format_info();
    if (!has_valid_pixel_storage(source) || (info.channel_count != 3 && info.channel_count != 4)
        || (info.bits_per_channel != 8 && info.bits_per_channel != 16)) {
        return make_value_failure<PixelBuffer>(
            ImageErrorCode::UnsupportedPixelFormat,
            "Logo resize supports only RGB/RGBA 8/16-bit pixel formats.");
    }

    try {
        const auto  target_format = info.has_alpha ? PixelFormat::Rgba16 : PixelFormat::Rgb16;
        PixelBuffer target(source.width(), source.height(), target_format);
        const auto  source_max = info.bits_per_channel == 8 ? 255.0 : 65535.0;
        const auto  scale      = 65535.0 / source_max;
        for (std::size_t y = 0; y < source.height(); ++y) {
            for (std::size_t x = 0; x < source.width(); ++x) {
                if (info.has_alpha) {
                    const auto alpha = static_cast<double>(read_channel(source, x, y, 3)) * scale;
                    for (std::size_t channel = 0; channel < 3; ++channel) {
                        const auto premultiplied =
                            static_cast<double>(read_channel(source, x, y, channel)) * alpha
                            / source_max;
                        write_channel(
                            target, x, y, channel, quantize_sample(premultiplied, 65535.0));
                    }
                    write_channel(target, x, y, 3, quantize_sample(alpha, 65535.0));
                } else {
                    for (std::size_t channel = 0; channel < 3; ++channel) {
                        write_channel(
                            target,
                            x,
                            y,
                            channel,
                            quantize_sample(static_cast<double>(read_channel(source, x, y, channel))
                                                * scale,
                                            65535.0));
                    }
                }
            }
        }

        return ImageResult<PixelBuffer>::success(std::move(target));
    } catch (const std::bad_alloc &) {
        return make_value_failure<PixelBuffer>(
            ImageErrorCode::RasterizationFailed,
            "Not enough memory for the Logo premultiplied 16-bit buffer.");
    } catch (const std::exception &exception) {
        return make_value_failure<PixelBuffer>(ImageErrorCode::RasterizationFailed,
                                               std::string("Logo premultiply failed: ")
                                                   + exception.what());
    }
}

[[nodiscard]] ImageResult<PixelBuffer>
resample_horizontal(const PixelBuffer &source, std::size_t target_width, LogoResizeFilter filter)
{
    const auto info = source.format_info();
    if (!has_valid_pixel_storage(source) || target_width == 0 || info.bits_per_channel != 16) {
        return make_value_failure<PixelBuffer>(
            ImageErrorCode::InvalidInput,
            "Logo horizontal resample requires a valid 16-bit source and a positive target width.");
    }

    try {
        PixelBuffer target(target_width, source.height(), source.format());
        for (std::size_t y = 0; y < source.height(); ++y) {
            for (std::size_t x = 0; x < target_width; ++x) {
                for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                    const auto value = resample_1d(
                        [&](std::size_t index) {
                            return static_cast<double>(read_channel(source, index, y, channel));
                        },
                        source.width(),
                        target_width,
                        x,
                        filter);
                    write_channel(target, x, y, channel, quantize_sample(value, 65535.0));
                }
            }
        }

        return ImageResult<PixelBuffer>::success(std::move(target));
    } catch (const std::bad_alloc &) {
        return make_value_failure<PixelBuffer>(
            ImageErrorCode::RasterizationFailed,
            "Not enough memory for the Logo horizontal resample buffer.");
    } catch (const std::exception &exception) {
        return make_value_failure<PixelBuffer>(ImageErrorCode::RasterizationFailed,
                                               std::string("Logo horizontal resample failed: ")
                                                   + exception.what());
    }
}

[[nodiscard]] ImageResult<PixelBuffer>
resample_vertical(const PixelBuffer &source, std::size_t target_height, LogoResizeFilter filter)
{
    const auto info = source.format_info();
    if (!has_valid_pixel_storage(source) || target_height == 0 || info.bits_per_channel != 16) {
        return make_value_failure<PixelBuffer>(
            ImageErrorCode::InvalidInput,
            "Logo vertical resample requires a valid 16-bit source and a positive target height.");
    }

    try {
        PixelBuffer target(source.width(), target_height, source.format());
        for (std::size_t y = 0; y < target_height; ++y) {
            for (std::size_t x = 0; x < source.width(); ++x) {
                for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                    const auto value = resample_1d(
                        [&](std::size_t index) {
                            return static_cast<double>(read_channel(source, x, index, channel));
                        },
                        source.height(),
                        target_height,
                        y,
                        filter);
                    write_channel(target, x, y, channel, quantize_sample(value, 65535.0));
                }
            }
        }

        return ImageResult<PixelBuffer>::success(std::move(target));
    } catch (const std::bad_alloc &) {
        return make_value_failure<PixelBuffer>(
            ImageErrorCode::RasterizationFailed,
            "Not enough memory for the Logo vertical resample buffer.");
    } catch (const std::exception &exception) {
        return make_value_failure<PixelBuffer>(ImageErrorCode::RasterizationFailed,
                                               std::string("Logo vertical resample failed: ")
                                                   + exception.what());
    }
}

// Unpremultiplies 16-bit premultiplied samples and quantizes them back into
// the source pixel format. Fully transparent samples reset to black to avoid
// RGB contamination.
[[nodiscard]] ImageResult<PixelBuffer> finalize_from_16(const PixelBuffer &source,
                                                        PixelFormat        target_format)
{
    const auto source_info = source.format_info();
    const auto target_info = get_pixel_format_info(target_format);
    if (!has_valid_pixel_storage(source) || source_info.bits_per_channel != 16
        || target_info.bytes_per_pixel == 0
        || target_info.channel_count != source_info.channel_count) {
        return make_value_failure<PixelBuffer>(
            ImageErrorCode::InvalidInput,
            "Logo finalize requires a valid 16-bit source and a matching target format.");
    }

    try {
        PixelBuffer target(source.width(), source.height(), target_format);
        const auto  target_max = target_info.bits_per_channel == 8 ? 255.0 : 65535.0;
        for (std::size_t y = 0; y < source.height(); ++y) {
            for (std::size_t x = 0; x < source.width(); ++x) {
                if (target_info.has_alpha) {
                    const auto alpha = static_cast<double>(read_channel(source, x, y, 3));
                    for (std::size_t channel = 0; channel < 3; ++channel) {
                        const auto unpremultiplied =
                            alpha > 0.0 ? static_cast<double>(read_channel(source, x, y, channel))
                                              * 65535.0 / alpha
                                        : 0.0;
                        write_channel(
                            target,
                            x,
                            y,
                            channel,
                            quantize_sample(unpremultiplied * (target_max / 65535.0), target_max));
                    }
                    write_channel(target,
                                  x,
                                  y,
                                  3,
                                  quantize_sample(alpha * (target_max / 65535.0), target_max));
                } else {
                    for (std::size_t channel = 0; channel < 3; ++channel) {
                        write_channel(
                            target,
                            x,
                            y,
                            channel,
                            quantize_sample(static_cast<double>(read_channel(source, x, y, channel))
                                                * (target_max / 65535.0),
                                            target_max));
                    }
                }
            }
        }

        return ImageResult<PixelBuffer>::success(std::move(target));
    } catch (const std::bad_alloc &) {
        return make_value_failure<PixelBuffer>(ImageErrorCode::RasterizationFailed,
                                               "Not enough memory for the Logo final buffer.");
    } catch (const std::exception &exception) {
        return make_value_failure<PixelBuffer>(ImageErrorCode::RasterizationFailed,
                                               std::string("Logo finalize failed: ")
                                                   + exception.what());
    }
}

// Per-axis filter selection: downscaling axes use Lanczos3 anti-aliasing;
// upscaling axes keep the legacy Bilinear kernel. 16-bit premultiplied
// intermediates prevent 8-bit quantization between the two passes.
[[nodiscard]] ImageResult<DecodedImage> resize_separable(const DecodedImage &source,
                                                         std::size_t         target_width,
                                                         std::size_t         target_height,
                                                         LogoResizeFilter    horizontal_filter,
                                                         LogoResizeFilter    vertical_filter)
{
    const auto &source_pixels = source.pixels();
    if (!has_valid_pixel_storage(source_pixels) || target_width == 0 || target_height == 0) {
        return make_value_failure<DecodedImage>(
            ImageErrorCode::InvalidInput,
            "Logo resize requires valid source pixels and positive target dimensions.");
    }

    try {
        auto premultiplied = promote_to_premultiplied_16(source_pixels);
        if (!premultiplied.succeeded()) {
            return ImageResult<DecodedImage>::failure(premultiplied.error());
        }

        auto horizontal =
            resample_horizontal(premultiplied.value(), target_width, horizontal_filter);
        if (!horizontal.succeeded()) {
            return ImageResult<DecodedImage>::failure(horizontal.error());
        }

        auto vertical = resample_vertical(horizontal.value(), target_height, vertical_filter);
        if (!vertical.succeeded()) {
            return ImageResult<DecodedImage>::failure(vertical.error());
        }

        auto final_pixels = finalize_from_16(vertical.value(), source_pixels.format());
        if (!final_pixels.succeeded()) {
            return ImageResult<DecodedImage>::failure(final_pixels.error());
        }

        return ImageResult<DecodedImage>::success(DecodedImage(
            std::move(final_pixels.value()), source.source_format(), source.color_profile()));
    } catch (const std::bad_alloc &) {
        return make_value_failure<DecodedImage>(ImageErrorCode::RasterizationFailed,
                                                "Not enough memory for the Logo separable resize.");
    } catch (const std::exception &exception) {
        return make_value_failure<DecodedImage>(ImageErrorCode::RasterizationFailed,
                                                std::string("Logo separable resize failed: ")
                                                    + exception.what());
    }
}

[[nodiscard]] ImageResult<DecodedImage>
resize_logo(const DecodedImage &source, std::size_t target_width, std::size_t target_height)
{
    const auto &source_pixels = source.pixels();
    // Downscaling axes use the scaled-support Lanczos3 reconstruction kernel
    // for a sharper anti-aliased edge.
    const auto horizontal_filter = target_width < source_pixels.width()
                                       ? LogoResizeFilter::Lanczos3
                                       : LogoResizeFilter::Bilinear;
    const auto vertical_filter   = target_height < source_pixels.height()
                                       ? LogoResizeFilter::Lanczos3
                                       : LogoResizeFilter::Bilinear;
    if (horizontal_filter == LogoResizeFilter::Bilinear
        && vertical_filter == LogoResizeFilter::Bilinear) {
        return resize_bilinear(source, target_width, target_height);
    }

    return resize_separable(
        source, target_width, target_height, horizontal_filter, vertical_filter);
}

struct ClipResult {
    std::int64_t destination_x = 0;
    std::int64_t destination_y = 0;
    std::size_t  source_x      = 0;
    std::size_t  source_y      = 0;
    std::size_t  width         = 0;
    std::size_t  height        = 0;
};

[[nodiscard]] ImageResult<std::optional<ClipResult>>
clip_logo_bounds(const RasterBounds           &bounds,
                 std::size_t                   padding,
                 const NativeContentPixelRect &clip_bounds,
                 const PixelBuffer            &destination_pixels)
{
    std::int64_t clip_left   = 0;
    std::int64_t clip_top    = 0;
    std::int64_t clip_right  = 0;
    std::int64_t clip_bottom = 0;
    if (!try_floor_to_int64(clip_bounds.x, clip_left)
        || !try_floor_to_int64(clip_bounds.y, clip_top)
        || !try_ceil_to_int64(clip_bounds.x + clip_bounds.width, clip_right)
        || !try_ceil_to_int64(clip_bounds.y + clip_bounds.height, clip_bottom)
        || padding > static_cast<std::size_t>(std::numeric_limits<std::int64_t>::max())
        || bounds.width > static_cast<std::size_t>(std::numeric_limits<std::int64_t>::max())
        || bounds.height > static_cast<std::size_t>(std::numeric_limits<std::int64_t>::max())
        || bounds.x
               > std::numeric_limits<std::int64_t>::max() - static_cast<std::int64_t>(bounds.width)
        || bounds.y
               > std::numeric_limits<std::int64_t>::max() - static_cast<std::int64_t>(bounds.height)
        || destination_pixels.width()
               > static_cast<std::size_t>(std::numeric_limits<std::int64_t>::max())
        || destination_pixels.height()
               > static_cast<std::size_t>(std::numeric_limits<std::int64_t>::max())) {
        return make_value_failure<std::optional<ClipResult>>(
            ImageErrorCode::InvalidInput,
            "Logo clipping bounds cannot be converted to safe physical coordinates.");
    }

    const auto pad           = static_cast<std::int64_t>(padding);
    const auto logic_right   = bounds.x + static_cast<std::int64_t>(bounds.width);
    const auto logic_bottom  = bounds.y + static_cast<std::int64_t>(bounds.height);
    // 计算叠加保护圈后的源位图覆盖区间，避免接近 int64 极值时出现有符号加减溢出。
    const auto padded_left =
        bounds.x >= std::numeric_limits<std::int64_t>::min() + pad
            ? bounds.x - pad
            : std::numeric_limits<std::int64_t>::min();
    const auto padded_top =
        bounds.y >= std::numeric_limits<std::int64_t>::min() + pad
            ? bounds.y - pad
            : std::numeric_limits<std::int64_t>::min();
    const auto padded_right =
        logic_right <= std::numeric_limits<std::int64_t>::max() - pad
            ? logic_right + pad
            : std::numeric_limits<std::int64_t>::max();
    const auto padded_bottom =
        logic_bottom <= std::numeric_limits<std::int64_t>::max() - pad
            ? logic_bottom + pad
            : std::numeric_limits<std::int64_t>::max();

    const auto left   = std::max({padded_left, clip_left, std::int64_t{0}});
    const auto top    = std::max({padded_top, clip_top, std::int64_t{0}});
    const auto right  = std::min({
        padded_right,
        clip_right,
        static_cast<std::int64_t>(destination_pixels.width()),
    });
    const auto bottom = std::min({
        padded_bottom,
        clip_bottom,
        static_cast<std::int64_t>(destination_pixels.height()),
    });
    if (right <= left || bottom <= top) {
        return ImageResult<std::optional<ClipResult>>::success(std::nullopt);
    }

    return ImageResult<std::optional<ClipResult>>::success(ClipResult{
        .destination_x = left,
        .destination_y = top,
        .source_x      = static_cast<std::size_t>(left - padded_left),
        .source_y      = static_cast<std::size_t>(top - padded_top),
        .width         = static_cast<std::size_t>(right - left),
        .height        = static_cast<std::size_t>(bottom - top),
    });
}

[[nodiscard]] ImageResult<DecodedImage> crop_image(const DecodedImage &source,
                                                   const ClipResult   &clip)
{
    const auto &source_pixels = source.pixels();
    if (!has_valid_pixel_storage(source_pixels) || clip.source_x > source_pixels.width()
        || clip.source_y > source_pixels.height()
        || clip.width > source_pixels.width() - clip.source_x
        || clip.height > source_pixels.height() - clip.source_y) {
        return make_value_failure<DecodedImage>(ImageErrorCode::InvalidInput,
                                                "Logo crop is outside the rasterized Logo bounds.");
    }

    try {
        PixelBuffer cropped(clip.width, clip.height, source_pixels.format());
        const auto  bytes_per_pixel =
            static_cast<std::size_t>(source_pixels.format_info().bytes_per_pixel);
        const auto copy_width = clip.width * bytes_per_pixel;
        for (std::size_t row_index = 0; row_index < clip.height; ++row_index) {
            const auto source_row = source_pixels.row(clip.source_y + row_index);
            std::memcpy(cropped.row(row_index).data(),
                        source_row.data() + (clip.source_x * bytes_per_pixel),
                        copy_width);
        }

        return ImageResult<DecodedImage>::success(
            DecodedImage(std::move(cropped), source.source_format(), source.color_profile()));
    } catch (const std::bad_alloc &) {
        return make_value_failure<DecodedImage>(ImageErrorCode::RasterizationFailed,
                                                "Not enough memory to crop the rasterized Logo.");
    } catch (const std::exception &exception) {
        return make_value_failure<DecodedImage>(ImageErrorCode::RasterizationFailed,
                                                std::string("Logo crop failed: ")
                                                    + exception.what());
    }
}

[[nodiscard]] MonochromeLogoAnalysis analyze_monochrome_logo(const DecodedImage &image,
                                                               std::size_t         padding = 0U)
{
    const auto       &pixels = image.pixels();
    const std::size_t inset =
        (padding <= std::numeric_limits<std::size_t>::max() / 2U
         && padding * 2U < pixels.width() && padding * 2U < pixels.height())
            ? padding
            : 0U;
    const auto  format      = pixels.format_info();
    const auto  maximum     = format.bits_per_channel == 16 ? 65535.0 : 255.0;
    bool        transparent = false;
    double      darkest     = 1.0;
    double      lightest    = 0.0;
    // 跳过外围透明抗锯齿保护圈，仅扫描原始 Logo 主体区域，避免不透明单色图被误判为透明底。
    for (std::size_t y = inset; y < pixels.height() - inset; ++y) {
        for (std::size_t x = inset; x < pixels.width() - inset; ++x) {
            const auto alpha = format.has_alpha ? read_channel(pixels, x, y, 3) / maximum : 1.0;
            transparent      = transparent || alpha < 0.99;
            if (alpha < 0.03) {
                continue;
            }
            const auto red   = read_channel(pixels, x, y, 0) / maximum;
            const auto green = read_channel(pixels, x, y, 1) / maximum;
            const auto blue  = read_channel(pixels, x, y, 2) / maximum;
            // Gray anti-aliasing and small JPEG errors count as monochrome;
            // even a small colored brand detail keeps the original raster.
            if (std::max({red, green, blue}) - std::min({red, green, blue}) > 12.0 / 255.0) {
                return {};
            }
            const auto tone = (red + green + blue) / 3.0;
            darkest         = std::min(darkest, tone);
            lightest        = std::max(lightest, tone);
        }
    }
    if (transparent) {
        return {.can_tint = true};
    }

    std::array<double, 4> corners;
    std::size_t           index = 0;
    for (const auto y : {inset, pixels.height() - 1U - inset}) {
        for (const auto x : {inset, pixels.width() - 1U - inset}) {
            corners[index++] = (read_channel(pixels, x, y, 0) + read_channel(pixels, x, y, 1)
                                + read_channel(pixels, x, y, 2))
                               / (3.0 * maximum);
        }
    }
    const auto [minimum_corner, maximum_corner] =
        std::minmax_element(corners.begin(), corners.end());
    const auto background = (corners[0] + corners[1] + corners[2] + corners[3]) / 4.0;
    if (*maximum_corner - *minimum_corner <= 0.1 && lightest - darkest >= 0.2
        && (background >= 0.9 || background <= 0.1)) {
        return {.can_tint = true, .opaque_background = background};
    }
    return {};
}

struct PreparedLogo {
    CachedLogo             image;
    MonochromeLogoAnalysis analysis;
    std::size_t            padding = 0U;
};

[[nodiscard]] LogoVerticalContentBounds analyze_vertical_content_bounds(const DecodedImage &image)
{
    const auto    &pixels          = image.pixels();
    const auto     format          = pixels.format_info();
    const auto     maximum         = format.bits_per_channel == 16 ? 65535.0 : 255.0;
    constexpr auto alpha_threshold = 0.03;
    constexpr auto white_threshold = 1.0 - 12.0 / 255.0;

    bool transparent = false;
    if (format.has_alpha) {
        for (std::size_t y = 0; y < pixels.height() && !transparent; ++y) {
            for (std::size_t x = 0; x < pixels.width(); ++x) {
                if (read_channel(pixels, x, y, 3) / maximum < 0.99) {
                    transparent = true;
                    break;
                }
            }
        }
    }
    const auto is_white = [&](std::size_t x, std::size_t y) {
        return read_channel(pixels, x, y, 0) / maximum >= white_threshold
               && read_channel(pixels, x, y, 1) / maximum >= white_threshold
               && read_channel(pixels, x, y, 2) / maximum >= white_threshold;
    };
    if (!transparent) {
        // Only a consistent near-white matte is eligible for color-based
        // trimming. Colored backgrounds remain part of the brand artwork.
        for (const auto y : {std::size_t(0), pixels.height() - 1}) {
            for (const auto x : {std::size_t(0), pixels.width() - 1}) {
                if (!is_white(x, y)) {
                    return {};
                }
            }
        }
    }

    std::size_t top    = pixels.height();
    std::size_t bottom = 0;
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            const auto foreground = transparent
                                        ? read_channel(pixels, x, y, 3) / maximum >= alpha_threshold
                                        : !is_white(x, y);
            if (foreground) {
                top    = std::min(top, y);
                bottom = y + 1;
                break;
            }
        }
    }
    if (top >= bottom) {
        return {};
    }
    const auto height = static_cast<double>(pixels.height());
    return {static_cast<double>(top) / height, static_cast<double>(bottom) / height};
}

[[nodiscard]] ImageResult<PreparedLogo>
prepare_logo_raster(const NativeResolvedLogo &logo,
                    std::size_t               width,
                    std::size_t               height,
                    InfoBarLogoRenderTiming  *timing = nullptr)
{
    const std::size_t padding = logo.format == NativeLogoFormat::Svg ? kSvgAntiAliasPad : 0U;
    const auto        cache_key = make_logo_cache_key(logo, width, height);
    const auto        lookup    = logo_raster_cache().find(cache_key);
    if (lookup.image.has_value()) {
        return ImageResult<PreparedLogo>::success({*lookup.image, lookup.analysis, padding});
    }
    const auto decode_started = SteadyClock::now();
    auto       rasterized = logo.format == NativeLogoFormat::Svg
                                ? rasterize_svg(logo, width, height, padding)
                                : decode_raster_logo(logo);
    if (timing != nullptr) {
        timing->decode_microseconds = elapsed_microseconds(decode_started);
    }
    if (!rasterized.succeeded()) {
        return ImageResult<PreparedLogo>::failure(rasterized.error());
    }
    if (logo.format != NativeLogoFormat::Svg
        && !matches_raster_intrinsic_size(rasterized.value(), logo.intrinsic_size)) {
        return ImageResult<PreparedLogo>::failure(
            {ImageErrorCode::InvalidImageData,
             "Raster Logo intrinsic dimensions do not match the Managed LogoRegistry resolution."});
    }
    const auto resize_started = SteadyClock::now();
    auto       resized        = logo.format == NativeLogoFormat::Svg
                                    ? std::move(rasterized)
                                    : resize_logo(rasterized.value(), width, height);
    if (timing != nullptr) {
        timing->resize_microseconds = elapsed_microseconds(resize_started);
    }
    if (!resized.succeeded()) {
        return ImageResult<PreparedLogo>::failure(resized.error());
    }
    auto       owned    = std::make_shared<DecodedImage>(std::move(resized).take_value());
    const auto analysis = analyze_monochrome_logo(*owned, padding);
    logo_raster_cache().insert(
        cache_key, owned, analysis, cached_logo_storage_bytes(*owned), lookup.generation);
    return ImageResult<PreparedLogo>::success({std::move(owned), analysis, padding});
}

[[nodiscard]] ImageResult<DecodedImage>
tint_logo(const DecodedImage    &source,
          const NativeArgbColor &color,
          std::optional<double>  opaque_background = std::nullopt)
{
    const auto &pixels = source.pixels();
    const auto  format = pixels.format_info();
    const auto  target_format =
        format.bits_per_channel == 16 ? PixelFormat::Rgba16 : PixelFormat::Rgba8;
    PixelBuffer tinted(pixels.width(), pixels.height(), target_format);
    const auto  scale   = format.bits_per_channel == 16 ? 257U : 1U;
    const auto  maximum = format.bits_per_channel == 16 ? 65535U : 255U;
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            auto alpha = format.has_alpha
                             ? static_cast<std::uint32_t>(read_channel(pixels, x, y, 3))
                             : maximum;
            if (opaque_background.has_value()) {
                const auto tone = (static_cast<double>(read_channel(pixels, x, y, 0))
                                   + read_channel(pixels, x, y, 1) + read_channel(pixels, x, y, 2))
                                  / (3.0 * maximum);
                const auto background = *opaque_background;
                const auto coverage   = background >= 0.5 ? (background - tone) / background
                                                          : (tone - background) / (1.0 - background);
                alpha =
                    static_cast<std::uint32_t>(std::round(alpha * std::clamp(coverage, 0.0, 1.0)));
            }
            write_channel(tinted, x, y, 0, static_cast<std::uint16_t>(color.red * scale));
            write_channel(tinted, x, y, 1, static_cast<std::uint16_t>(color.green * scale));
            write_channel(tinted, x, y, 2, static_cast<std::uint16_t>(color.blue * scale));
            write_channel(
                tinted, x, y, 3, static_cast<std::uint16_t>((alpha * color.alpha + 127U) / 255U));
        }
    }
    // Tint colors are sRGB declarations, not numbers in the original asset's
    // ICC space. Keep alpha precision, and let the compositor convert this
    // newly sRGB-colored layer into the destination profile.
    const auto srgb_profile = RgbColorProfile::create_srgb();
    if (!srgb_profile.succeeded()) {
        return ImageResult<DecodedImage>::failure(srgb_profile.error());
    }
    return ImageResult<DecodedImage>::success(
        DecodedImage(std::move(tinted),
                     source.source_format(),
                     ColorProfile{.icc_data = srgb_profile.value().icc_data()}));
}

// Fade a private cropped/tinted layer, preserving its RGB samples and profile.
// Cached source rasters are shared by opaque and translucent appearances.
[[nodiscard]] DecodedImage apply_logo_opacity(const DecodedImage &source, double opacity)
{
    const auto &pixels  = source.pixels();
    const auto  format  = pixels.format_info();
    const auto  maximum = format.bits_per_channel == 16 ? 65535U : 255U;
    PixelBuffer faded(pixels.width(),
                      pixels.height(),
                      format.bits_per_channel == 16 ? PixelFormat::Rgba16 : PixelFormat::Rgba8);
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            for (std::size_t channel = 0; channel < 3; ++channel) {
                write_channel(faded, x, y, channel, read_channel(pixels, x, y, channel));
            }
            const auto alpha = format.has_alpha
                                   ? static_cast<std::uint32_t>(read_channel(pixels, x, y, 3))
                                   : maximum;
            write_channel(faded, x, y, 3, static_cast<std::uint16_t>(std::round(alpha * opacity)));
        }
    }
    return DecodedImage(std::move(faded), source.source_format(), source.color_profile());
}

[[nodiscard]] const NativeLogoResource *select_logo_variant(const NativeResolvedLogo &logo) noexcept
{
    if (logo.preserve_color || !logo.tint_color.has_value() || logo.tint_color->alpha != 255) {
        return nullptr;
    }
    const auto &color = *logo.tint_color;
    if (color.red == 0 && color.green == 0 && color.blue == 0 && logo.black_variant.has_value()) {
        return &*logo.black_variant;
    }
    if (color.red == 255 && color.green == 255 && color.blue == 255
        && logo.white_variant.has_value()) {
        return &*logo.white_variant;
    }
    return nullptr;
}

} // namespace

ImageResult<LogoVerticalContentBounds>
InfoBarLogoRenderer::measure_vertical_content_bounds(const NativeResolvedLogo &logo)
{
    const auto width  = logo.intrinsic_size.width_px;
    const auto height = logo.intrinsic_size.height_px;
    if (!std::isfinite(width) || width <= 0.0 || !std::isfinite(height) || height <= 0.0) {
        return make_value_failure<LogoVerticalContentBounds>(
            ImageErrorCode::InvalidInput,
            "Logo content measurement requires positive finite intrinsic dimensions.");
    }
    try {
        // SVG measurement uses a fixed source-space resolution, independent
        // of preview quality, export size, and the eventual foreground tint.
        const auto scale = 1024.0 / std::max(width, height);
        auto       source =
            logo.format == NativeLogoFormat::Svg
                      ? rasterize_svg(logo,
                                static_cast<std::size_t>(std::max(1.0, std::round(width * scale))),
                                static_cast<std::size_t>(std::max(1.0, std::round(height * scale))))
                      : decode_raster_logo(logo);
        if (!source.succeeded()) {
            return ImageResult<LogoVerticalContentBounds>::failure(source.error());
        }
        if (!has_valid_pixel_storage(source.value().pixels())
            || (logo.format != NativeLogoFormat::Svg
                && !matches_raster_intrinsic_size(source.value(), logo.intrinsic_size))) {
            return make_value_failure<LogoVerticalContentBounds>(
                ImageErrorCode::InvalidImageData,
                "Logo content measurement does not match its intrinsic dimensions.");
        }
        return ImageResult<LogoVerticalContentBounds>::success(
            analyze_vertical_content_bounds(source.value()));
    } catch (const std::exception &exception) {
        return make_value_failure<LogoVerticalContentBounds>(
            ImageErrorCode::RasterizationFailed,
            std::string("Logo content measurement failed: ") + exception.what());
    }
}

void InfoBarLogoRenderer::invalidate_cache() noexcept
{
    logo_raster_cache().invalidate();
}

ImageResult<bool> InfoBarLogoRenderer::supports_auto_foreground(const NativeLogoInfoBarItem &logo)
{
    if (logo.logo.preserve_color) {
        return ImageResult<bool>::success(false);
    }
    const auto bounds = resolve_raster_bounds(logo.bounds);
    if (!bounds.succeeded()) {
        return ImageResult<bool>::failure(bounds.error());
    }
    try {
        const auto prepared =
            prepare_logo_raster(logo.logo, bounds.value().width, bounds.value().height);
        return prepared.succeeded()
                   ? ImageResult<bool>::success(prepared.value().analysis.can_tint
                                                || logo.logo.black_variant.has_value()
                                                || logo.logo.white_variant.has_value())
                   : ImageResult<bool>::failure(prepared.error());
    } catch (const std::exception &exception) {
        return ImageResult<bool>::failure(
            {ImageErrorCode::RasterizationFailed,
             std::string("Automatic Logo classification failed: ") + exception.what()});
    }
}

ImageResult<void> InfoBarLogoRenderer::render(DecodedImage                &destination,
                                              const NativeLogoInfoBarItem &logo,
                                              InfoBarLogoRenderTiming     *timing)
{
    if (timing != nullptr) {
        *timing = {};
    }

    if (!std::isfinite(logo.logo.opacity) || logo.logo.opacity < 0.0 || logo.logo.opacity > 1.0) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "Graphic opacity must be finite in 0..1.");
    }
    if (!has_valid_pixel_storage(destination.pixels())) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "Logo rasterization requires valid destination pixel storage.");
    }

    const auto bounds = resolve_raster_bounds(logo.bounds);
    if (!bounds.succeeded()) {
        return ImageResult<void>::failure(bounds.error());
    }

    try {
        auto prepared =
            prepare_logo_raster(logo.logo, bounds.value().width, bounds.value().height, timing);
        if (!prepared.succeeded()) {
            return ImageResult<void>::failure(prepared.error());
        }
        // Validate the base resource before choosing a color version. A variant
        // carries its own intrinsic metadata and shares the file/size LRU.
        const auto *variant = select_logo_variant(logo.logo);
        if (variant != nullptr) {
            const NativeResolvedLogo resource{
                .resource_path  = variant->resource_path,
                .format         = variant->format,
                .intrinsic_size = variant->intrinsic_size,
            };
            InfoBarLogoRenderTiming variant_timing;
            prepared = prepare_logo_raster(resource,
                                           bounds.value().width,
                                           bounds.value().height,
                                           timing == nullptr ? nullptr : &variant_timing);
            if (timing != nullptr) {
                timing->decode_microseconds += variant_timing.decode_microseconds;
                timing->resize_microseconds += variant_timing.resize_microseconds;
            }
            if (!prepared.succeeded()) {
                return ImageResult<void>::failure(prepared.error());
            }
        }
        const auto &scaled  = prepared.value().image;
        const auto  padding = prepared.value().padding;

        const auto clipped =
            clip_logo_bounds(bounds.value(), padding, logo.clip_bounds, destination.pixels());
        if (!clipped.succeeded()) {
            return ImageResult<void>::failure(clipped.error());
        }

        if (!clipped.value().has_value()) {
            return ImageResult<void>::success();
        }

        const auto composite_started = SteadyClock::now();
        const auto cropped           = crop_image(*scaled, *clipped.value());
        if (!cropped.succeeded()) {
            return ImageResult<void>::failure(cropped.error());
        }

        std::optional<DecodedImage> tinted;
        const DecodedImage         *layer = &cropped.value();
        const auto                  analysis =
            logo.logo.auto_foreground ? prepared.value().analysis : MonochromeLogoAnalysis{};
        if (!logo.logo.preserve_color && variant == nullptr && logo.logo.tint_color.has_value()
            && (!logo.logo.auto_foreground || analysis.can_tint)) {
            auto result =
                tint_logo(cropped.value(), *logo.logo.tint_color, analysis.opaque_background);
            if (!result.succeeded()) {
                return ImageResult<void>::failure(result.error());
            }
            tinted.emplace(std::move(result).take_value());
            layer = &*tinted;
        }

        std::optional<DecodedImage> faded;
        if (logo.logo.opacity != 1.0) {
            faded.emplace(apply_logo_opacity(*layer, logo.logo.opacity));
            layer = &*faded;
        }
        const auto result = ColorManagedCompositor::composite(
            destination, *layer, clipped.value()->destination_x, clipped.value()->destination_y);
        if (timing != nullptr) {
            timing->composite_microseconds = elapsed_microseconds(composite_started);
        }
        return result;
    } catch (const std::bad_alloc &) {
        return make_failure(ImageErrorCode::RasterizationFailed,
                            "Not enough memory to decode or rasterize the Logo resource.");
    } catch (const std::exception &exception) {
        return make_failure(ImageErrorCode::RasterizationFailed,
                            std::string("Logo rasterization failed: ") + exception.what());
    }
}

} // namespace watermark::core
