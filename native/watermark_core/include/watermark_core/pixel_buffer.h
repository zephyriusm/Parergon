#pragma once

#include <cstddef>
#include <span>
#include <vector>

#include "watermark_core/pixel_format.h"

namespace watermark::core {

/// <summary>
/// Owns interleaved CPU pixel bytes. Row stride is expressed in bytes and may include padding.
/// </summary>
class PixelBuffer {
public:
    PixelBuffer() noexcept = default;

    PixelBuffer(std::size_t width, std::size_t height, PixelFormat format);

    PixelBuffer(std::size_t width, std::size_t height, PixelFormat format, std::size_t row_stride);

    ~PixelBuffer() = default;

    PixelBuffer(const PixelBuffer &)            = delete;
    PixelBuffer &operator=(const PixelBuffer &) = delete;

    PixelBuffer(PixelBuffer &&other) noexcept;
    PixelBuffer &operator=(PixelBuffer &&other) noexcept;

    [[nodiscard]] bool            is_empty() const noexcept;
    [[nodiscard]] std::size_t     width() const noexcept;
    [[nodiscard]] std::size_t     height() const noexcept;
    [[nodiscard]] PixelFormat     format() const noexcept;
    [[nodiscard]] PixelFormatInfo format_info() const noexcept;
    [[nodiscard]] std::size_t     row_stride() const noexcept;
    [[nodiscard]] std::size_t     tight_row_stride() const noexcept;
    [[nodiscard]] std::size_t     size_bytes() const noexcept;

    /// <summary>
    /// Returns one full storage row, including any trailing row-stride padding.
    /// </summary>
    [[nodiscard]] std::span<std::byte> row(std::size_t row_index);

    /// <summary>
    /// Returns one full storage row, including any trailing row-stride padding.
    /// </summary>
    [[nodiscard]] std::span<const std::byte> row(std::size_t row_index) const;

private:
    [[nodiscard]] static std::size_t checked_multiply(std::size_t left, std::size_t right);
    [[nodiscard]] static std::size_t calculate_tight_row_stride(std::size_t width,
                                                                PixelFormat format);

    std::size_t            _width      = 0;
    std::size_t            _height     = 0;
    PixelFormat            _format     = PixelFormat::Rgb8;
    std::size_t            _row_stride = 0;
    std::vector<std::byte> _storage;
};

} // namespace watermark::core
