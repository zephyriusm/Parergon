#pragma once

#include <cstdint>

namespace watermark::core {

/// <summary>
/// Interleaved CPU pixel layouts. RGBA layouts use straight, non-premultiplied alpha.
/// Color-space interpretation is intentionally not encoded here.
/// </summary>
enum class PixelFormat : std::uint32_t {
    Rgb8,
    Rgba8,
    Rgb16,
    Rgba16,
};

struct PixelFormatInfo {
    std::uint8_t channel_count    = 0;
    std::uint8_t bits_per_channel = 0;
    std::uint8_t bytes_per_pixel  = 0;
    bool         has_alpha        = false;
};

/// <summary>
/// Returns an all-zero value for an unsupported enum value. PixelBuffer rejects such values.
/// </summary>
[[nodiscard]] constexpr PixelFormatInfo get_pixel_format_info(PixelFormat format) noexcept
{
    switch (format) {
        case PixelFormat::Rgb8:
            return PixelFormatInfo{
                .channel_count    = 3,
                .bits_per_channel = 8,
                .bytes_per_pixel  = 3,
                .has_alpha        = false,
            };
        case PixelFormat::Rgba8:
            return PixelFormatInfo{
                .channel_count    = 4,
                .bits_per_channel = 8,
                .bytes_per_pixel  = 4,
                .has_alpha        = true,
            };
        case PixelFormat::Rgb16:
            return PixelFormatInfo{
                .channel_count    = 3,
                .bits_per_channel = 16,
                .bytes_per_pixel  = 6,
                .has_alpha        = false,
            };
        case PixelFormat::Rgba16:
            return PixelFormatInfo{
                .channel_count    = 4,
                .bits_per_channel = 16,
                .bytes_per_pixel  = 8,
                .has_alpha        = true,
            };
        default:
            return PixelFormatInfo{};
    }
}

[[nodiscard]] constexpr bool is_supported_pixel_format(PixelFormat format) noexcept
{
    return get_pixel_format_info(format).bytes_per_pixel != 0;
}

} // namespace watermark::core
