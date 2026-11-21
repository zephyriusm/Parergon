#include "watermark_core/pixel_buffer.h"

#include <limits>
#include <stdexcept>
#include <utility>

namespace watermark::core {

PixelBuffer::PixelBuffer(std::size_t width, std::size_t height, PixelFormat format)
    : PixelBuffer(width, height, format, calculate_tight_row_stride(width, format))
{}

PixelBuffer::PixelBuffer(std::size_t width,
                         std::size_t height,
                         PixelFormat format,
                         std::size_t row_stride)
    : _width(width), _height(height), _format(format), _row_stride(row_stride)
{
    if (width == 0 || height == 0) {
        throw std::invalid_argument("Pixel buffer dimensions must be positive.");
    }

    if (!is_supported_pixel_format(format)) {
        throw std::invalid_argument("Pixel buffer format is not supported.");
    }

    const auto minimum_row_stride = calculate_tight_row_stride(width, format);
    if (row_stride < minimum_row_stride) {
        throw std::invalid_argument("Pixel buffer row stride is smaller than its pixel data.");
    }

    const auto storage_size = checked_multiply(row_stride, height);
    if (storage_size > _storage.max_size()) {
        throw std::length_error("Pixel buffer byte size exceeds vector capacity.");
    }

    _storage.resize(storage_size);
}

PixelBuffer::PixelBuffer(PixelBuffer &&other) noexcept
    : _width(std::exchange(other._width, 0)),
      _height(std::exchange(other._height, 0)),
      _format(std::exchange(other._format, PixelFormat::Rgb8)),
      _row_stride(std::exchange(other._row_stride, 0)),
      _storage(std::move(other._storage))
{}

PixelBuffer &PixelBuffer::operator=(PixelBuffer &&other) noexcept
{
    if (this != &other) {
        _width      = std::exchange(other._width, 0);
        _height     = std::exchange(other._height, 0);
        _format     = std::exchange(other._format, PixelFormat::Rgb8);
        _row_stride = std::exchange(other._row_stride, 0);
        _storage    = std::move(other._storage);
    }

    return *this;
}

bool PixelBuffer::is_empty() const noexcept
{
    return _storage.empty();
}

std::size_t PixelBuffer::width() const noexcept
{
    return _width;
}

std::size_t PixelBuffer::height() const noexcept
{
    return _height;
}

PixelFormat PixelBuffer::format() const noexcept
{
    return _format;
}

PixelFormatInfo PixelBuffer::format_info() const noexcept
{
    return get_pixel_format_info(_format);
}

std::size_t PixelBuffer::row_stride() const noexcept
{
    return _row_stride;
}

std::size_t PixelBuffer::tight_row_stride() const noexcept
{
    return static_cast<std::size_t>(format_info().bytes_per_pixel) * _width;
}

std::size_t PixelBuffer::size_bytes() const noexcept
{
    return _storage.size();
}

std::span<std::byte> PixelBuffer::row(std::size_t row_index)
{
    if (row_index >= _height) {
        throw std::out_of_range("Pixel buffer row index is outside the image.");
    }

    return std::span<std::byte>(_storage.data() + (row_index * _row_stride), _row_stride);
}

std::span<const std::byte> PixelBuffer::row(std::size_t row_index) const
{
    if (row_index >= _height) {
        throw std::out_of_range("Pixel buffer row index is outside the image.");
    }

    return std::span<const std::byte>(_storage.data() + (row_index * _row_stride), _row_stride);
}

std::size_t PixelBuffer::checked_multiply(std::size_t left, std::size_t right)
{
    if (left != 0 && right > std::numeric_limits<std::size_t>::max() / left) {
        throw std::overflow_error("Pixel buffer byte size overflows std::size_t.");
    }

    return left * right;
}

std::size_t PixelBuffer::calculate_tight_row_stride(std::size_t width, PixelFormat format)
{
    const auto info = get_pixel_format_info(format);
    if (info.bytes_per_pixel == 0) {
        throw std::invalid_argument("Pixel buffer format is not supported.");
    }

    return checked_multiply(width, static_cast<std::size_t>(info.bytes_per_pixel));
}

} // namespace watermark::core
