#pragma once

#include <cstdint>

namespace watermark::core {

/// <summary>
/// Encoded container formats understood by the native image boundary.
/// New formats are added here together with a codec implementation in a later phase.
/// </summary>
enum class ImageFormat : std::uint32_t {
    Jpeg,
    Png,
};

[[nodiscard]] constexpr bool is_supported_image_format(ImageFormat format) noexcept
{
    switch (format) {
        case ImageFormat::Jpeg:
        case ImageFormat::Png:
            return true;
        default:
            return false;
    }
}

} // namespace watermark::core
