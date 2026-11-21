#include <array>
#include <atomic>
#include <chrono>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <optional>
#include <span>
#include <string>
#include <string_view>
#include <system_error>
#include <utility>
#include <vector>

#include "watermark_core/color_management.h"
#include "watermark_core/decoded_image.h"
#include "watermark_core/encoded_image.h"
#include "watermark_core/image_error.h"
#include "watermark_core/pixel_buffer.h"
#include "watermark_core/png_decoder.h"
#include "watermark_core/png_encoder.h"

namespace {

using watermark::core::ColorProfile;
using watermark::core::DecodedImage;
using watermark::core::DecodeOptions;
using watermark::core::EncodedImage;
using watermark::core::ImageErrorCode;
using watermark::core::ImageFormat;
using watermark::core::PixelBuffer;
using watermark::core::PixelFormat;
using watermark::core::PngDecoder;
using watermark::core::PngEncodeOptions;
using watermark::core::PngEncoder;
using watermark::core::PngEncodeTiming;
using watermark::core::PngFilterStrategy;
using watermark::core::PngOutputBitDepth;
using watermark::core::RgbColorProfile;
using watermark::core::RgbColorSpaceDefinition;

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

[[nodiscard]] DecodedImage make_image(PixelFormat                 format,
                                      std::size_t                 width,
                                      std::size_t                 height,
                                      std::size_t                 padding       = 0,
                                      std::optional<ColorProfile> color_profile = std::nullopt)
{
    const auto bytes_per_pixel =
        static_cast<std::size_t>(watermark::core::get_pixel_format_info(format).bytes_per_pixel);
    PixelBuffer pixels(width, height, format, (width * bytes_per_pixel) + padding);
    for (std::size_t y = 0; y < height; ++y) {
        auto row = pixels.row(y);
        for (auto &byte : row) {
            byte = std::byte{0xA5};
        }

        for (std::size_t x = 0; x < width * bytes_per_pixel; ++x) {
            row[x] = std::byte{static_cast<unsigned char>((x * 17 + y * 29) % 256)};
        }
    }

    return DecodedImage(std::move(pixels), ImageFormat::Jpeg, std::move(color_profile));
}

void store_host_order_u16(std::span<std::byte> row, std::size_t offset, std::uint16_t value)
{
    std::memcpy(row.data() + offset, &value, sizeof(value));
}

[[nodiscard]] DecodedImage
make_16bit_image(PixelFormat format, std::size_t width, std::size_t height)
{
    const auto bytes_per_pixel =
        static_cast<std::size_t>(watermark::core::get_pixel_format_info(format).bytes_per_pixel);
    PixelBuffer pixels(width, height, format);
    for (std::size_t y = 0; y < height; ++y) {
        auto row = pixels.row(y);
        for (std::size_t offset = 0; offset < width * bytes_per_pixel; offset += 2) {
            const auto value =
                static_cast<std::uint16_t>((offset * 257U + y * 911U + 0x1234U) & 0xFFFFU);
            store_host_order_u16(row, offset, value);
        }
    }

    return DecodedImage(std::move(pixels), ImageFormat::Jpeg);
}

[[nodiscard]] DecodedImage
make_uniform_16bit_image(std::size_t width, std::size_t height, std::uint16_t value)
{
    PixelBuffer pixels(width, height, PixelFormat::Rgb16);
    for (std::size_t y = 0; y < height; ++y) {
        auto row = pixels.row(y);
        for (std::size_t x = 0; x < width; ++x) {
            for (std::size_t channel = 0; channel < 3; ++channel) {
                store_host_order_u16(row, (x * 6U) + (channel * 2U), value);
            }
        }
    }

    return DecodedImage(std::move(pixels), ImageFormat::Png);
}

[[nodiscard]] DecodedImage make_rgba8_alpha_image()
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
    return DecodedImage(std::move(pixels), ImageFormat::Jpeg);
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

[[nodiscard]] bool has_png_signature(const EncodedImage &image)
{
    constexpr unsigned char k_signature[] = {137, 80, 78, 71, 13, 10, 26, 10};
    if (image.format != ImageFormat::Png || image.data.size() < std::size(k_signature)) {
        return false;
    }

    for (std::size_t index = 0; index < std::size(k_signature); ++index) {
        if (std::to_integer<unsigned char>(image.data[index]) != k_signature[index]) {
            return false;
        }
    }

    return true;
}

[[nodiscard]] bool has_exact_effective_pixels(const PixelBuffer            &pixels,
                                              const std::vector<std::byte> &expected)
{
    if (expected.size() != pixels.tight_row_stride() * pixels.height()) {
        return false;
    }

    std::size_t expected_index = 0;
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        const auto row = pixels.row(y);
        for (std::size_t x = 0; x < pixels.tight_row_stride(); ++x, ++expected_index) {
            if (row[x] != expected[expected_index]) {
                return false;
            }
        }
    }

    return true;
}

[[nodiscard]] bool round_trips_exactly(const EncodedImage           &encoded,
                                       PixelFormat                   expected_format,
                                       std::size_t                   expected_width,
                                       std::size_t                   expected_height,
                                       const std::vector<std::byte> &expected_pixels)
{
    TemporaryEncodedFile file(".png");
    if (!file.write(encoded.data)) {
        return false;
    }

    PngDecoder decoder;
    auto       result = decoder.decode(file.path(), DecodeOptions{});
    if (!result.succeeded()) {
        return false;
    }

    const auto image = std::move(result).take_value();
    if (image.source_format() != ImageFormat::Png) {
        return false;
    }

    if (image.pixels().format() != expected_format) {
        return false;
    }

    if (image.pixels().width() != expected_width || image.pixels().height() != expected_height) {
        return false;
    }

    return has_exact_effective_pixels(image.pixels(), expected_pixels);
}

[[nodiscard]] bool encodes_rgb8_exactly()
{
    const auto image           = make_image(PixelFormat::Rgb8, 11, 7);
    const auto expected_pixels = copy_effective_pixels(image.pixels());

    PngEncoder encoder;
    auto       result = encoder.encode(image, PngEncodeOptions{});
    if (!result.succeeded() || encoder.format() != ImageFormat::Png) {
        return false;
    }

    const auto encoded = std::move(result).take_value();
    return has_png_signature(encoded)
           && round_trips_exactly(encoded, PixelFormat::Rgb8, 11, 7, expected_pixels);
}

[[nodiscard]] bool preserves_rgba8_alpha_exactly()
{
    const auto image           = make_rgba8_alpha_image();
    const auto expected_pixels = copy_effective_pixels(image.pixels());

    PngEncoder encoder;
    const auto result = encoder.encode(image, PngEncodeOptions{});
    return result.succeeded()
           && round_trips_exactly(result.value(),
                                  PixelFormat::Rgba8,
                                  image.pixels().width(),
                                  image.pixels().height(),
                                  expected_pixels);
}

[[nodiscard]] bool supports_16bit_png_round_trips()
{
    const auto rgb16           = make_16bit_image(PixelFormat::Rgb16, 9, 5);
    const auto rgba16          = make_16bit_image(PixelFormat::Rgba16, 7, 4);
    const auto rgb16_expected  = copy_effective_pixels(rgb16.pixels());
    const auto rgba16_expected = copy_effective_pixels(rgba16.pixels());

    PngEncoder encoder;
    const auto rgb16_result  = encoder.encode(rgb16, PngEncodeOptions{});
    const auto rgba16_result = encoder.encode(rgba16, PngEncodeOptions{});
    if (!rgb16_result.succeeded() || !rgba16_result.succeeded()) {
        return false;
    }

    if (!round_trips_exactly(rgb16_result.value(),
                             PixelFormat::Rgb16,
                             rgb16.pixels().width(),
                             rgb16.pixels().height(),
                             rgb16_expected)) {
        return false;
    }

    return round_trips_exactly(rgba16_result.value(),
                               PixelFormat::Rgba16,
                               rgba16.pixels().width(),
                               rgba16.pixels().height(),
                               rgba16_expected);
}

[[nodiscard]] bool exports_16bit_png_as_dithered_8bit_when_requested()
{
    const auto source = make_uniform_16bit_image(8, 8, 0x1080U);
    PngEncoder encoder;
    const auto encoded = encoder.encode(source,
                                        PngEncodeOptions{
                                            .output_bit_depth     = PngOutputBitDepth::Eight,
                                            .dither_16bit_to_8bit = true,
                                        });
    if (!encoded.succeeded()) {
        return false;
    }

    TemporaryEncodedFile file(".png");
    if (!file.write(encoded.value().data)) {
        return false;
    }

    PngDecoder decoder;
    const auto decoded = decoder.decode(file.path(), DecodeOptions{});
    if (!decoded.succeeded() || decoded.value().pixels().format() != PixelFormat::Rgb8
        || decoded.value().pixels().width() != 8 || decoded.value().pixels().height() != 8) {
        return false;
    }

    bool has_lower_quantization  = false;
    bool has_higher_quantization = false;
    for (std::size_t y = 0; y < decoded.value().pixels().height(); ++y) {
        const auto row = decoded.value().pixels().row(y);
        for (std::size_t x = 0; x < decoded.value().pixels().tight_row_stride(); ++x) {
            const auto sample = std::to_integer<std::uint8_t>(row[x]);
            has_lower_quantization |= sample == 16U;
            has_higher_quantization |= sample == 17U;
            if (sample != 16U && sample != 17U) {
                return false;
            }
        }
    }

    return has_lower_quantization && has_higher_quantization;
}

[[nodiscard]] bool respects_padded_input_stride()
{
    const auto image           = make_image(PixelFormat::Rgb8, 13, 6, 11);
    const auto expected_pixels = copy_effective_pixels(image.pixels());

    PngEncoder encoder;
    const auto result = encoder.encode(image, PngEncodeOptions{});
    return result.succeeded()
           && round_trips_exactly(result.value(),
                                  PixelFormat::Rgb8,
                                  image.pixels().width(),
                                  image.pixels().height(),
                                  expected_pixels);
}

[[nodiscard]] bool accepts_compression_levels_and_rejects_invalid_values()
{
    const auto image           = make_image(PixelFormat::Rgb8, 8, 8);
    const auto expected_pixels = copy_effective_pixels(image.pixels());
    PngEncoder encoder;

    const auto no_compression = encoder.encode(image, PngEncodeOptions{.compression_level = 0});
    const auto default_compression =
        encoder.encode(image, PngEncodeOptions{.compression_level = 6});
    const auto maximum_compression =
        encoder.encode(image, PngEncodeOptions{.compression_level = 9});
    const auto below_range = encoder.encode(image, PngEncodeOptions{.compression_level = -1});
    const auto above_range = encoder.encode(image, PngEncodeOptions{.compression_level = 10});

    return no_compression.succeeded() && default_compression.succeeded()
           && maximum_compression.succeeded()
           && round_trips_exactly(no_compression.value(), PixelFormat::Rgb8, 8, 8, expected_pixels)
           && round_trips_exactly(
               default_compression.value(), PixelFormat::Rgb8, 8, 8, expected_pixels)
           && round_trips_exactly(
               maximum_compression.value(), PixelFormat::Rgb8, 8, 8, expected_pixels)
           && !below_range.succeeded() && below_range.error().code == ImageErrorCode::InvalidInput
           && !above_range.succeeded() && above_range.error().code == ImageErrorCode::InvalidInput;
}

[[nodiscard]] bool supports_explicit_png_filters()
{
    const auto image           = make_image(PixelFormat::Rgb8, 9, 7);
    const auto expected_pixels = copy_effective_pixels(image.pixels());
    constexpr std::array<PngFilterStrategy, 6> filters{
        PngFilterStrategy::Default,
        PngFilterStrategy::None,
        PngFilterStrategy::Sub,
        PngFilterStrategy::Up,
        PngFilterStrategy::Average,
        PngFilterStrategy::Paeth,
    };

    PngEncoder encoder;
    for (const auto filter : filters) {
        const auto encoded = encoder.encode(image, PngEncodeOptions{.filter_strategy = filter});
        if (!encoded.succeeded()
            || !round_trips_exactly(encoded.value(),
                                    PixelFormat::Rgb8,
                                    image.pixels().width(),
                                    image.pixels().height(),
                                    expected_pixels)) {
            return false;
        }
    }

    const auto invalid = encoder.encode(image,
                                        PngEncodeOptions{
                                            .filter_strategy = static_cast<PngFilterStrategy>(999),
                                        });
    return !invalid.succeeded() && invalid.error().code == ImageErrorCode::InvalidInput;
}

[[nodiscard]] std::optional<DecodedImage> decode_png_image(const EncodedImage &encoded)
{
    TemporaryEncodedFile file(".png");
    if (!file.write(encoded.data)) {
        return std::nullopt;
    }

    PngDecoder decoder;
    auto       decoded = decoder.decode(file.path(), DecodeOptions{});
    if (!decoded.succeeded()) {
        return std::nullopt;
    }
    return std::move(decoded).take_value();
}

[[nodiscard]] bool has_same_png_content(const DecodedImage &left, const DecodedImage &right)
{
    if (left.pixels().format() != right.pixels().format()
        || left.pixels().width() != right.pixels().width()
        || left.pixels().height() != right.pixels().height()
        || copy_effective_pixels(left.pixels()) != copy_effective_pixels(right.pixels())
        || left.color_profile().has_value() != right.color_profile().has_value()) {
        return false;
    }

    return !left.color_profile().has_value()
           || left.color_profile()->icc_data == right.color_profile()->icc_data;
}

[[nodiscard]] bool
prepared_encodes_are_lossless_for_profile(PixelFormat                   format,
                                          const std::vector<std::byte> &profile_data)
{
    const auto source = make_image(format, 13, 9, 7, ColorProfile{.icc_data = profile_data});
    PngEncoder encoder;
    const auto prepared = encoder.prepare_for_encoding(source, PngOutputBitDepth::Eight, true);
    if (!prepared.succeeded() || prepared.value().was_quantized()
        || &prepared.value().image() != &source) {
        return false;
    }

    constexpr std::array<std::pair<int, PngFilterStrategy>, 6> configurations{
        std::pair{1, PngFilterStrategy::Default},
        std::pair{1, PngFilterStrategy::Average},
        std::pair{1, PngFilterStrategy::None},
        std::pair{3, PngFilterStrategy::Default},
        std::pair{3, PngFilterStrategy::Average},
        std::pair{3, PngFilterStrategy::None},
    };

    std::optional<DecodedImage>           baseline;
    std::optional<std::vector<std::byte>> repeated_encoded_bytes;
    for (const auto [compression_level, filter_strategy] : configurations) {
        const auto encoded =
            encoder.encode_prepared(prepared.value(), compression_level, filter_strategy);
        if (!encoded.succeeded()) {
            return false;
        }

        auto decoded = decode_png_image(encoded.value());
        if (!decoded.has_value() || !has_same_png_content(source, *decoded)) {
            return false;
        }
        if (baseline.has_value() && !has_same_png_content(*baseline, *decoded)) {
            return false;
        }
        if (!baseline.has_value()) {
            baseline.emplace(std::move(*decoded));
        }

        if (compression_level == 1 && filter_strategy == PngFilterStrategy::Default) {
            if (!repeated_encoded_bytes.has_value()) {
                repeated_encoded_bytes.emplace(encoded.value().data);
            } else if (*repeated_encoded_bytes != encoded.value().data) {
                return false;
            }
        }
    }

    const auto repeated = encoder.encode_prepared(prepared.value(), 1, PngFilterStrategy::Default);
    return repeated.succeeded() && repeated_encoded_bytes.has_value()
           && *repeated_encoded_bytes == repeated.value().data;
}

[[nodiscard]] bool prepared_default_8bit_encoding_is_stable()
{
    const auto      source = make_16bit_image(PixelFormat::Rgb16, 11, 7);
    PngEncoder      encoder;
    PngEncodeTiming preparation_timing;
    const auto      prepared =
        encoder.prepare_for_encoding(source, PngOutputBitDepth::Eight, true, &preparation_timing);
    if (!prepared.succeeded() || !prepared.value().was_quantized()
        || preparation_timing.quantization_microseconds == 0
        || prepared.value().image().pixels().format() != PixelFormat::Rgb8) {
        return false;
    }

    PngEncodeTiming first_timing;
    PngEncodeTiming second_timing;
    const auto      first =
        encoder.encode_prepared(prepared.value(), 1, PngFilterStrategy::Average, &first_timing);
    const auto second =
        encoder.encode_prepared(prepared.value(), 3, PngFilterStrategy::None, &second_timing);
    if (!first.succeeded() || !second.succeeded() || first_timing.quantization_microseconds != 0
        || second_timing.quantization_microseconds != 0) {
        return false;
    }

    const auto first_decoded  = decode_png_image(first.value());
    const auto second_decoded = decode_png_image(second.value());
    return first_decoded.has_value() && second_decoded.has_value()
           && has_same_png_content(*first_decoded, *second_decoded);
}

[[nodiscard]] bool prepared_follow_source_preserves_16bit_samples()
{
    const auto source          = make_16bit_image(PixelFormat::Rgba16, 9, 5);
    const auto expected_pixels = copy_effective_pixels(source.pixels());
    PngEncoder encoder;
    const auto prepared =
        encoder.prepare_for_encoding(source, PngOutputBitDepth::PreserveSource, true);
    if (!prepared.succeeded() || prepared.value().was_quantized()
        || &prepared.value().image() != &source) {
        return false;
    }

    const auto encoded = encoder.encode_prepared(prepared.value(), 1, PngFilterStrategy::Average);
    return encoded.succeeded()
           && round_trips_exactly(encoded.value(),
                                  PixelFormat::Rgba16,
                                  source.pixels().width(),
                                  source.pixels().height(),
                                  expected_pixels);
}

[[nodiscard]] bool prepared_encodes_preserve_profiles_and_rgba()
{
    const auto srgb         = RgbColorProfile::create_srgb();
    const auto display_p3   = RgbColorProfile::from_rgb_color_space(RgbColorSpaceDefinition{
          .white_point_x  = 0.3127,
          .white_point_y  = 0.3290,
          .red_x          = 0.6800,
          .red_y          = 0.3200,
          .green_x        = 0.2650,
          .green_y        = 0.6900,
          .blue_x         = 0.1500,
          .blue_y         = 0.0600,
          .transfer_gamma = 2.2,
    });
    const auto adobe_rgb    = RgbColorProfile::from_rgb_color_space(RgbColorSpaceDefinition{
           .white_point_x  = 0.3127,
           .white_point_y  = 0.3290,
           .red_x          = 0.6400,
           .red_y          = 0.3300,
           .green_x        = 0.2100,
           .green_y        = 0.7100,
           .blue_x         = 0.1500,
           .blue_y         = 0.0600,
           .transfer_gamma = 2.2,
    });
    const auto prophoto_rgb = RgbColorProfile::from_rgb_color_space(RgbColorSpaceDefinition{
        .white_point_x  = 0.3457,
        .white_point_y  = 0.3585,
        .red_x          = 0.7347,
        .red_y          = 0.2653,
        .green_x        = 0.1596,
        .green_y        = 0.8404,
        .blue_x         = 0.0366,
        .blue_y         = 0.0001,
        .transfer_gamma = 1.8,
    });
    if (!srgb.succeeded() || !display_p3.succeeded() || !adobe_rgb.succeeded()
        || !prophoto_rgb.succeeded()) {
        return false;
    }

    return prepared_encodes_are_lossless_for_profile(PixelFormat::Rgb8, srgb.value().icc_data())
           && prepared_encodes_are_lossless_for_profile(PixelFormat::Rgb8,
                                                        display_p3.value().icc_data())
           && prepared_encodes_are_lossless_for_profile(PixelFormat::Rgb8,
                                                        adobe_rgb.value().icc_data())
           && prepared_encodes_are_lossless_for_profile(PixelFormat::Rgb8,
                                                        prophoto_rgb.value().icc_data())
           && prepared_encodes_are_lossless_for_profile(PixelFormat::Rgba8,
                                                        display_p3.value().icc_data());
}

[[nodiscard]] bool rejects_a_moved_from_image()
{
    auto         source = make_image(PixelFormat::Rgb8, 4, 4);
    DecodedImage destination(std::move(source));
    PngEncoder   encoder;
    const auto   result = encoder.encode(source, PngEncodeOptions{});
    return !result.succeeded() && result.error().code == ImageErrorCode::InvalidInput
           && !destination.pixels().is_empty();
}

} // namespace

int main()
{
    if (!encodes_rgb8_exactly()) {
        return 1;
    }

    if (!preserves_rgba8_alpha_exactly()) {
        return 2;
    }

    if (!supports_16bit_png_round_trips()) {
        return 3;
    }

    if (!exports_16bit_png_as_dithered_8bit_when_requested()) {
        return 4;
    }

    if (!respects_padded_input_stride()) {
        return 5;
    }

    if (!accepts_compression_levels_and_rejects_invalid_values()) {
        return 6;
    }

    if (!supports_explicit_png_filters()) {
        return 7;
    }

    if (!prepared_default_8bit_encoding_is_stable()) {
        return 8;
    }

    if (!prepared_follow_source_preserves_16bit_samples()) {
        return 9;
    }

    if (!prepared_encodes_preserve_profiles_and_rgba()) {
        return 10;
    }

    if (!rejects_a_moved_from_image()) {
        return 11;
    }

    return 0;
}
