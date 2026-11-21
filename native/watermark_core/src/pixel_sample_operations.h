#pragma once

#include <cstddef>
#include <cstdint>
#include <cstring>

#include "watermark_core/pixel_buffer.h"

namespace watermark::core::detail {

[[nodiscard]] inline std::uint16_t read_channel(const watermark::core::PixelBuffer &pixels,
                                                std::size_t                         x,
                                                std::size_t                         y,
                                                std::size_t                         channel)
{
    const auto format            = pixels.format_info();
    const auto bytes_per_channel = static_cast<std::size_t>(format.bits_per_channel / 8U);
    const auto offset =
        x * static_cast<std::size_t>(format.bytes_per_pixel) + channel * bytes_per_channel;
    const auto row = pixels.row(y);
    if (format.bits_per_channel == 8) {
        return std::to_integer<std::uint8_t>(row[offset]);
    }

    std::uint16_t sample = 0;
    std::memcpy(&sample, row.data() + offset, sizeof(sample));
    return sample;
}

inline void write_channel(watermark::core::PixelBuffer &pixels,
                          std::size_t                   x,
                          std::size_t                   y,
                          std::size_t                   channel,
                          std::uint16_t                 sample)
{
    const auto format            = pixels.format_info();
    const auto bytes_per_channel = static_cast<std::size_t>(format.bits_per_channel / 8U);
    const auto offset =
        x * static_cast<std::size_t>(format.bytes_per_pixel) + channel * bytes_per_channel;
    auto row = pixels.row(y);
    if (format.bits_per_channel == 8) {
        row[offset] = std::byte{static_cast<unsigned char>(sample)};
        return;
    }

    std::memcpy(row.data() + offset, &sample, sizeof(sample));
}

[[nodiscard]] inline std::uint16_t load_u16(const std::byte *source) noexcept
{
    std::uint16_t value = 0;
    std::memcpy(&value, source, sizeof(value));
    return value;
}

[[nodiscard]] inline std::uint8_t reduce_to_u8(std::uint16_t value) noexcept
{
    return static_cast<std::uint8_t>((static_cast<std::uint32_t>(value) + 128U) / 257U);
}

} // namespace watermark::core::detail
