#include <atomic>
#include <chrono>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <string>
#include <string_view>
#include <system_error>
#include <utility>
#include <vector>

#include "watermark_core/decoded_image.h"
#include "watermark_core/encoded_image.h"
#include "watermark_core/image_error.h"
#include "watermark_core/jpeg_decoder.h"
#include "watermark_core/jpeg_encoder.h"
#include "watermark_core/pixel_buffer.h"

namespace {

using watermark::core::DecodedImage;
using watermark::core::DecodeOptions;
using watermark::core::EncodedImage;
using watermark::core::ImageErrorCode;
using watermark::core::ImageFormat;
using watermark::core::JpegDecoder;
using watermark::core::JpegEncodeOptions;
using watermark::core::JpegEncoder;
using watermark::core::PixelBuffer;
using watermark::core::PixelFormat;

class TemporaryEncodedFile final {
public:
    explicit TemporaryEncodedFile(std::string_view extension)
        : _path(make_path(extension))
    {}

    ~TemporaryEncodedFile()
    {
        std::error_code error;
        std::filesystem::remove(_path, error);
    }

    TemporaryEncodedFile(const TemporaryEncodedFile &)            = delete;
    TemporaryEncodedFile &operator=(const TemporaryEncodedFile &) = delete;

    [[nodiscard]] const std::filesystem::path &path() const noexcept
    {
        return _path;
    }

    [[nodiscard]] bool write(const std::vector<std::byte> &data) const
    {
        std::ofstream output(_path, std::ios::binary | std::ios::trunc);
        if (!output) {
            return false;
        }

        output.write(reinterpret_cast<const char *>(data.data()),
                     static_cast<std::streamsize>(data.size()));
        return static_cast<bool>(output);
    }

private:
    [[nodiscard]] static std::filesystem::path make_path(std::string_view extension)
    {
        static std::atomic_uint64_t counter{};
        const auto timestamp = std::chrono::duration_cast<std::chrono::nanoseconds>(
                                   std::chrono::system_clock::now().time_since_epoch())
                                   .count();
        const auto filename = std::string("watermark-core-phase85-") + std::to_string(timestamp)
                              + "-"
                              + std::to_string(counter.fetch_add(1, std::memory_order_relaxed))
                              + std::string(extension);
        return std::filesystem::temp_directory_path() / filename;
    }

    std::filesystem::path _path;
};

[[nodiscard]] DecodedImage
make_rgb8_image(std::size_t width, std::size_t height, std::size_t padding = 0)
{
    PixelBuffer pixels(width, height, PixelFormat::Rgb8, (width * 3) + padding);
    for (std::size_t y = 0; y < height; ++y) {
        auto row = pixels.row(y);
        for (auto &byte : row) {
            byte = std::byte{0xA5};
        }

        for (std::size_t x = 0; x < width; ++x) {
            const auto value = static_cast<unsigned char>((x * 7 + y * 5) % 256);
            row[(x * 3) + 0] = std::byte{value};
            row[(x * 3) + 1] = std::byte{value};
            row[(x * 3) + 2] = std::byte{value};
        }
    }

    return DecodedImage(std::move(pixels), ImageFormat::Png);
}

[[nodiscard]] DecodedImage make_rgba8_image()
{
    PixelBuffer pixels(3, 1, PixelFormat::Rgba8);
    auto        row = pixels.row(0);
    row[0]          = std::byte{255};
    row[1]          = std::byte{0};
    row[2]          = std::byte{0};
    row[3]          = std::byte{255};
    row[4]          = std::byte{0};
    row[5]          = std::byte{255};
    row[6]          = std::byte{0};
    row[7]          = std::byte{128};
    row[8]          = std::byte{0};
    row[9]          = std::byte{0};
    row[10]         = std::byte{255};
    row[11]         = std::byte{0};
    return DecodedImage(std::move(pixels), ImageFormat::Png);
}

[[nodiscard]] std::vector<std::byte> copy_effective_pixels(const PixelBuffer &pixels)
{
    std::vector<std::byte> data;
    data.reserve(pixels.tight_row_stride() * pixels.height());
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        const auto row = pixels.row(y);
        data.insert(data.end(), row.begin(), row.begin() + pixels.tight_row_stride());
    }

    return data;
}

[[nodiscard]] bool has_jpeg_markers(const EncodedImage &image)
{
    return image.format == ImageFormat::Jpeg && image.data.size() >= 4
           && std::to_integer<unsigned char>(image.data[0]) == 0xFF
           && std::to_integer<unsigned char>(image.data[1]) == 0xD8
           && std::to_integer<unsigned char>(image.data[image.data.size() - 2]) == 0xFF
           && std::to_integer<unsigned char>(image.data.back()) == 0xD9;
}

[[nodiscard]] bool has_acceptable_average_error(const PixelBuffer            &pixels,
                                                const std::vector<std::byte> &expected)
{
    if (pixels.format() != PixelFormat::Rgb8
        || expected.size() != pixels.tight_row_stride() * pixels.height()) {
        return false;
    }

    double      total_error    = 0.0;
    std::size_t expected_index = 0;
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        const auto row = pixels.row(y);
        for (std::size_t x = 0; x < pixels.tight_row_stride(); ++x, ++expected_index) {
            const auto actual   = std::to_integer<int>(row[x]);
            const auto original = std::to_integer<int>(expected[expected_index]);
            total_error += std::abs(actual - original);
        }
    }

    return total_error / static_cast<double>(expected.size()) <= 5.0;
}

[[nodiscard]] bool
decodes_with_expected_shape_and_quality(const EncodedImage           &encoded,
                                        std::size_t                   expected_width,
                                        std::size_t                   expected_height,
                                        const std::vector<std::byte> &expected_pixels)
{
    TemporaryEncodedFile file(".jpg");
    if (!file.write(encoded.data)) {
        return false;
    }

    JpegDecoder decoder;
    auto        result = decoder.decode(file.path(), DecodeOptions{});
    if (!result.succeeded()) {
        return false;
    }

    const auto image = std::move(result).take_value();
    return image.source_format() == ImageFormat::Jpeg
           && image.pixels().format() == PixelFormat::Rgb8
           && image.pixels().width() == expected_width && image.pixels().height() == expected_height
           && has_acceptable_average_error(image.pixels(), expected_pixels);
}

[[nodiscard]] bool encodes_rgb8_to_memory_and_round_trips()
{
    const auto image           = make_rgb8_image(32, 24);
    const auto expected_pixels = copy_effective_pixels(image.pixels());

    JpegEncoder encoder;
    auto        result = encoder.encode(image, JpegEncodeOptions{});
    if (!result.succeeded() || encoder.format() != ImageFormat::Jpeg) {
        return false;
    }

    const auto encoded = std::move(result).take_value();
    return has_jpeg_markers(encoded)
           && decodes_with_expected_shape_and_quality(encoded, 32, 24, expected_pixels);
}

[[nodiscard]] bool respects_padded_input_stride()
{
    const auto image           = make_rgb8_image(19, 11, 13);
    const auto expected_pixels = copy_effective_pixels(image.pixels());

    JpegEncoder encoder;
    const auto  result = encoder.encode(image, JpegEncodeOptions{.quality = 95});
    if (!result.succeeded()) {
        return false;
    }

    return decodes_with_expected_shape_and_quality(
        result.value(), image.pixels().width(), image.pixels().height(), expected_pixels);
}

[[nodiscard]] bool accepts_quality_boundaries_and_rejects_invalid_values()
{
    const auto  image = make_rgb8_image(8, 8);
    JpegEncoder encoder;

    const auto lowest      = encoder.encode(image, JpegEncodeOptions{.quality = 0});
    const auto highest     = encoder.encode(image, JpegEncodeOptions{.quality = 100});
    const auto below_range = encoder.encode(image, JpegEncodeOptions{.quality = -1});
    const auto above_range = encoder.encode(image, JpegEncodeOptions{.quality = 101});

    return lowest.succeeded() && highest.succeeded() && !below_range.succeeded()
           && below_range.error().code == ImageErrorCode::InvalidInput && !above_range.succeeded()
           && above_range.error().code == ImageErrorCode::InvalidInput;
}

[[nodiscard]] bool rejects_rgba8_without_alpha_conversion()
{
    const auto  image = make_rgba8_image();
    JpegEncoder encoder;
    const auto  result = encoder.encode(image, JpegEncodeOptions{});
    return !result.succeeded() && result.error().code == ImageErrorCode::UnsupportedPixelFormat;
}

[[nodiscard]] bool rejects_a_moved_from_image()
{
    auto         source = make_rgb8_image(4, 4);
    DecodedImage destination(std::move(source));
    JpegEncoder  encoder;
    const auto   result = encoder.encode(source, JpegEncodeOptions{});
    return !result.succeeded() && result.error().code == ImageErrorCode::InvalidInput
           && !destination.pixels().is_empty();
}

} // namespace

int main()
{
    if (!encodes_rgb8_to_memory_and_round_trips()) {
        return 1;
    }

    if (!respects_padded_input_stride()) {
        return 2;
    }

    if (!accepts_quality_boundaries_and_rejects_invalid_values()) {
        return 3;
    }

    if (!rejects_rgba8_without_alpha_conversion()) {
        return 4;
    }

    if (!rejects_a_moved_from_image()) {
        return 5;
    }

    return 0;
}
