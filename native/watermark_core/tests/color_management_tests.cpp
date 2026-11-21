#include <algorithm>
#include <array>
#include <atomic>
#include <chrono>
#include <cstddef>
#include <cstdint>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <span>
#include <string>
#include <string_view>
#include <system_error>
#include <utility>
#include <vector>

#include "watermark_core/color_management.h"
#include "watermark_core/decoded_image.h"
#include "watermark_core/image_error.h"
#include "watermark_core/jpeg_decoder.h"
#include "watermark_core/jpeg_encoder.h"
#include "watermark_core/pixel_buffer.h"
#include "watermark_core/png_decoder.h"
#include "watermark_core/png_encoder.h"

namespace {

using watermark::core::ColorProfile;
using watermark::core::ColorRenderingIntent;
using watermark::core::ColorTransform;
using watermark::core::DecodedImage;
using watermark::core::DecodeOptions;
using watermark::core::ImageErrorCode;
using watermark::core::ImageFormat;
using watermark::core::JpegDecoder;
using watermark::core::JpegEncodeOptions;
using watermark::core::JpegEncoder;
using watermark::core::PixelBuffer;
using watermark::core::PixelFormat;
using watermark::core::PngDecoder;
using watermark::core::PngEncodeOptions;
using watermark::core::PngEncoder;
using watermark::core::resolve_image_color_profile;
using watermark::core::RgbColorProfile;
using watermark::core::RgbColorSpaceDefinition;

constexpr std::byte k_padding_byte{0xA5};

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
        const auto filename = std::string("watermark-core-phase861-") + std::to_string(timestamp)
                              + "-"
                              + std::to_string(counter.fetch_add(1, std::memory_order_relaxed))
                              + std::string(extension);
        return std::filesystem::temp_directory_path() / filename;
    }

    std::filesystem::path _path;
};

[[nodiscard]] std::vector<std::byte> read_binary_file(const std::filesystem::path &path)
{
    std::ifstream input(path, std::ios::binary | std::ios::ate);
    if (!input) {
        return {};
    }

    const auto byte_count = input.tellg();
    if (byte_count <= 0) {
        return {};
    }

    std::vector<std::byte> data(static_cast<std::size_t>(byte_count));
    input.seekg(0, std::ios::beg);
    input.read(reinterpret_cast<char *>(data.data()), static_cast<std::streamsize>(data.size()));
    return input ? data : std::vector<std::byte>{};
}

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
        auto row = pixels.row(y);
        std::fill(row.begin(), row.end(), k_padding_byte);
        if (format_info.bits_per_channel == 8) {
            for (std::size_t x = 0; x < width; ++x) {
                const auto offset = x * format_info.bytes_per_pixel;
                row[offset + 0]   = std::byte{static_cast<unsigned char>(19 + x * 37 + y * 13)};
                row[offset + 1]   = std::byte{static_cast<unsigned char>(73 + x * 17 + y * 29)};
                row[offset + 2]   = std::byte{static_cast<unsigned char>(211 - x * 23 - y * 11)};
                if (format_info.has_alpha) {
                    row[offset + 3] =
                        std::byte{static_cast<unsigned char>(x == 0 ? 0 : (x == 1 ? 128 : 255))};
                }
            }
        } else {
            for (std::size_t x = 0; x < width; ++x) {
                const auto offset = x * format_info.bytes_per_pixel;
                store_u16(
                    row, offset + 0, static_cast<std::uint16_t>(0x1234 + x * 0x1133 + y * 0x0299));
                store_u16(
                    row, offset + 2, static_cast<std::uint16_t>(0xA201 - x * 0x0911 - y * 0x0355));
                store_u16(
                    row, offset + 4, static_cast<std::uint16_t>(0x4310 + x * 0x0721 + y * 0x0153));
                if (format_info.has_alpha) {
                    store_u16(
                        row,
                        offset + 6,
                        static_cast<std::uint16_t>(x == 0 ? 0x0000 : (x == 1 ? 0x8000 : 0xFFFF)));
                }
            }
        }
    }

    return pixels;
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

[[nodiscard]] bool profiles_are_validated_and_missing_profiles_default_to_srgb(
    const std::filesystem::path &prophoto_profile_path)
{
    const auto srgb            = RgbColorProfile::create_srgb();
    const auto wide_gamut_data = read_binary_file(prophoto_profile_path);
    const auto wide_gamut      = RgbColorProfile::from_icc_bytes(wide_gamut_data);
    const auto malformed = RgbColorProfile::from_icc_bytes({std::byte{0x00}, std::byte{0x01}});

    DecodedImage image(std::move(make_pixels(PixelFormat::Rgb8, 2, 2)), ImageFormat::Png);
    const auto   resolved = resolve_image_color_profile(image);

    return srgb.succeeded() && !srgb.value().icc_data().empty() && wide_gamut.succeeded()
           && !wide_gamut.value().description().empty() && !malformed.succeeded()
           && malformed.error().code == ImageErrorCode::InvalidColorProfile && resolved.succeeded()
           && resolved.value().icc_data() == srgb.value().icc_data();
}

[[nodiscard]] bool creates_profiles_from_complete_png_chromaticities()
{
    const auto profile         = RgbColorProfile::from_rgb_color_space(RgbColorSpaceDefinition{
                .white_point_x  = 0.3127,
                .white_point_y  = 0.3290,
                .red_x          = 0.6400,
                .red_y          = 0.3300,
                .green_x        = 0.3000,
                .green_y        = 0.6000,
                .blue_x         = 0.1500,
                .blue_y         = 0.0600,
                .transfer_gamma = 2.2,
    });
    const auto invalid_profile = RgbColorProfile::from_rgb_color_space(RgbColorSpaceDefinition{
        .white_point_x  = 0.3127,
        .white_point_y  = 0.3290,
        .red_x          = 0.6400,
        .red_y          = 0.3300,
        .green_x        = 0.3000,
        .green_y        = 0.6000,
        .blue_x         = 0.1500,
        .blue_y         = 0.0600,
        .transfer_gamma = 0.0,
    });

    return profile.succeeded()
           && RgbColorProfile::from_icc_bytes(profile.value().icc_data()).succeeded()
           && !invalid_profile.succeeded()
           && invalid_profile.error().code == ImageErrorCode::InvalidColorProfile;
}

[[nodiscard]] bool accepts_all_rendering_intents()
{
    const auto srgb = RgbColorProfile::create_srgb();
    if (!srgb.succeeded()) {
        return false;
    }

    constexpr std::array intents{
        ColorRenderingIntent::Perceptual,
        ColorRenderingIntent::RelativeColorimetric,
        ColorRenderingIntent::Saturation,
        ColorRenderingIntent::AbsoluteColorimetric,
    };
    const auto source = make_pixels(PixelFormat::Rgba8, 3, 2, 5);
    for (const auto intent : intents) {
        const auto transform =
            ColorTransform::create(srgb.value(), srgb.value(), PixelFormat::Rgba8, intent);
        auto destination = make_pixels(PixelFormat::Rgba8, 3, 2, 9);
        if (!transform.succeeded() || !transform.value().apply(source, destination).succeeded()
            || !has_expected_padding(destination)) {
            return false;
        }

        for (std::size_t y = 0; y < source.height(); ++y) {
            const auto source_row      = source.row(y);
            const auto destination_row = destination.row(y);
            for (std::size_t offset = 0; offset < source.tight_row_stride(); ++offset) {
                const auto difference = std::abs(std::to_integer<int>(source_row[offset])
                                                 - std::to_integer<int>(destination_row[offset]));
                if (difference > (offset % 4 == 3 ? 0 : 1)) {
                    return false;
                }
            }
        }
    }

    return true;
}

[[nodiscard]] bool rejects_transform_inputs_in_existing_order()
{
    auto profile = RgbColorProfile::create_srgb();
    if (!profile.succeeded()) {
        return false;
    }

    auto       retained_profile = std::move(profile.value());
    const auto invalid_intent   = static_cast<ColorRenderingIntent>(99);
    const auto invalid_format   = ColorTransform::create(
        profile.value(), retained_profile, static_cast<PixelFormat>(99), invalid_intent);
    const auto invalid_intent_result = ColorTransform::create(
        profile.value(), retained_profile, PixelFormat::Rgb8, invalid_intent);
    const auto invalid_profile =
        ColorTransform::create(profile.value(), retained_profile, PixelFormat::Rgb8);
    return !invalid_format.succeeded()
           && invalid_format.error().code == ImageErrorCode::UnsupportedPixelFormat
           && invalid_format.error().message
                  == "Color conversion supports RGB/RGBA 8/16-bit pixel formats only."
           && !invalid_intent_result.succeeded()
           && invalid_intent_result.error().code == ImageErrorCode::InvalidInput
           && invalid_intent_result.error().message
                  == "The requested color rendering intent is not supported."
           && !invalid_profile.succeeded()
           && invalid_profile.error().code == ImageErrorCode::InvalidColorProfile
           && invalid_profile.error().message
                  == "A color transform requires valid source and target RGB profiles.";
}

[[nodiscard]] bool rejects_apply_inputs_without_changing_pixels()
{
    const auto srgb = RgbColorProfile::create_srgb();
    if (!srgb.succeeded()) {
        return false;
    }

    auto transform = ColorTransform::create(srgb.value(), srgb.value(), PixelFormat::Rgb8);
    if (!transform.succeeded()) {
        return false;
    }

    auto                         destination     = make_pixels(PixelFormat::Rgb8, 2, 1, 5);
    const auto                   destination_row = destination.row(0);
    const std::vector<std::byte> before(destination_row.begin(), destination_row.end());
    const auto                   wrong_format     = make_pixels(PixelFormat::Rgba8, 3, 1);
    const auto                   wrong_dimensions = make_pixels(PixelFormat::Rgb8, 3, 1);
    const auto                   format_result = transform.value().apply(wrong_format, destination);
    const auto  dimensions_result = transform.value().apply(wrong_dimensions, destination);
    const auto  self_result       = transform.value().apply(destination, destination);
    PixelBuffer empty_source;
    PixelBuffer empty_destination;
    const auto  empty_result       = transform.value().apply(empty_source, empty_destination);
    auto        moved_source       = make_pixels(PixelFormat::Rgb8, 2, 1, 5);
    auto        retained_source    = std::move(moved_source);
    const auto  moved_result       = transform.value().apply(moved_source, empty_destination);
    auto        retained_transform = std::move(transform.value());
    const auto  unavailable_result = transform.value().apply(wrong_format, destination);
    return !format_result.succeeded()
           && format_result.error().code == ImageErrorCode::UnsupportedPixelFormat
           && format_result.error().message
                  == "The source and destination formats must match the color transform format."
           && !dimensions_result.succeeded()
           && dimensions_result.error().code == ImageErrorCode::InvalidInput
           && dimensions_result.error().message
                  == "The source and destination dimensions must match for color conversion."
           && !self_result.succeeded() && self_result.error().code == ImageErrorCode::InvalidInput
           && self_result.error().message
                  == "Color conversion requires distinct source and destination pixel buffers."
           && !empty_result.succeeded() && empty_result.error().code == ImageErrorCode::InvalidInput
           && empty_result.error().message
                  == "The source or destination pixel storage is not valid for color conversion."
           && !moved_result.succeeded() && moved_result.error().code == ImageErrorCode::InvalidInput
           && moved_result.error().message == empty_result.error().message
           && !unavailable_result.succeeded()
           && unavailable_result.error().code == ImageErrorCode::InvalidInput
           && unavailable_result.error().message == "The color transform is no longer available."
           && empty_destination.is_empty()
           && std::equal(before.begin(), before.end(), destination.row(0).begin())
           && std::equal(before.begin(), before.end(), retained_source.row(0).begin());
}

[[nodiscard]] bool transforms_rgba8_with_padding_and_preserves_alpha()
{
    const auto srgb_result       = RgbColorProfile::create_srgb();
    const auto wide_gamut_result = RgbColorProfile::from_rgb_color_space(RgbColorSpaceDefinition{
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
    if (!srgb_result.succeeded() || !wide_gamut_result.succeeded()) {
        return false;
    }

    const auto  source = make_pixels(PixelFormat::Rgba8, 3, 2, 5);
    PixelBuffer wide_gamut_pixels(3, 2, PixelFormat::Rgba8, 17);
    for (std::size_t y = 0; y < wide_gamut_pixels.height(); ++y) {
        std::fill(wide_gamut_pixels.row(y).begin(), wide_gamut_pixels.row(y).end(), k_padding_byte);
    }

    const auto to_wide_gamut = ColorTransform::create(srgb_result.value(),
                                                      wide_gamut_result.value(),
                                                      PixelFormat::Rgba8,
                                                      ColorRenderingIntent::RelativeColorimetric);
    if (!to_wide_gamut.succeeded()
        || !to_wide_gamut.value().apply(source, wide_gamut_pixels).succeeded()
        || !has_expected_padding(wide_gamut_pixels)) {
        return false;
    }

    bool changed_color = false;
    for (std::size_t y = 0; y < source.height(); ++y) {
        const auto source_row      = source.row(y);
        const auto destination_row = wide_gamut_pixels.row(y);
        for (std::size_t x = 0; x < source.width(); ++x) {
            const auto offset = x * 4;
            if (source_row[offset + 3] != destination_row[offset + 3]) {
                return false;
            }

            changed_color = changed_color || source_row[offset + 0] != destination_row[offset + 0]
                            || source_row[offset + 1] != destination_row[offset + 1]
                            || source_row[offset + 2] != destination_row[offset + 2];
        }
    }

    PixelBuffer restored(3, 2, PixelFormat::Rgba8, 17);
    for (std::size_t y = 0; y < restored.height(); ++y) {
        std::fill(restored.row(y).begin(), restored.row(y).end(), k_padding_byte);
    }

    const auto to_srgb =
        ColorTransform::create(wide_gamut_result.value(), srgb_result.value(), PixelFormat::Rgba8);
    if (!to_srgb.succeeded() || !to_srgb.value().apply(wide_gamut_pixels, restored).succeeded()
        || !has_expected_padding(restored)) {
        return false;
    }

    for (std::size_t y = 0; y < source.height(); ++y) {
        const auto source_row   = source.row(y);
        const auto restored_row = restored.row(y);
        for (std::size_t x = 0; x < source.width(); ++x) {
            const auto offset = x * 4;
            for (std::size_t channel = 0; channel < 3; ++channel) {
                const auto source_value   = std::to_integer<int>(source_row[offset + channel]);
                const auto restored_value = std::to_integer<int>(restored_row[offset + channel]);
                if (std::abs(source_value - restored_value) > 16) {
                    return false;
                }
            }

            if (source_row[offset + 3] != restored_row[offset + 3]) {
                return false;
            }
        }
    }

    return changed_color;
}

[[nodiscard]] bool validates_a_real_prophoto_rgb_profile(const std::filesystem::path &profile_path)
{
    const auto profile_data = read_binary_file(profile_path);
    const auto profile      = RgbColorProfile::from_icc_bytes(profile_data);
    return profile.succeeded() && !profile.value().icc_data().empty();
}

[[nodiscard]] bool transforms_rgba16_without_touching_padding()
{
    const auto srgb_result       = RgbColorProfile::create_srgb();
    const auto wide_gamut_result = RgbColorProfile::from_rgb_color_space(RgbColorSpaceDefinition{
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
    if (!srgb_result.succeeded() || !wide_gamut_result.succeeded()) {
        return false;
    }

    const auto  source = make_pixels(PixelFormat::Rgba16, 3, 2, 6);
    PixelBuffer wide_gamut_pixels(3, 2, PixelFormat::Rgba16, 30);
    for (std::size_t y = 0; y < wide_gamut_pixels.height(); ++y) {
        std::fill(wide_gamut_pixels.row(y).begin(), wide_gamut_pixels.row(y).end(), k_padding_byte);
    }

    const auto to_wide_gamut =
        ColorTransform::create(srgb_result.value(), wide_gamut_result.value(), PixelFormat::Rgba16);
    if (!to_wide_gamut.succeeded()
        || !to_wide_gamut.value().apply(source, wide_gamut_pixels).succeeded()
        || !has_expected_padding(wide_gamut_pixels)) {
        return false;
    }

    PixelBuffer restored(3, 2, PixelFormat::Rgba16, 30);
    for (std::size_t y = 0; y < restored.height(); ++y) {
        std::fill(restored.row(y).begin(), restored.row(y).end(), k_padding_byte);
    }

    const auto to_srgb =
        ColorTransform::create(wide_gamut_result.value(), srgb_result.value(), PixelFormat::Rgba16);
    if (!to_srgb.succeeded() || !to_srgb.value().apply(wide_gamut_pixels, restored).succeeded()
        || !has_expected_padding(restored)) {
        return false;
    }

    for (std::size_t y = 0; y < source.height(); ++y) {
        const auto source_row   = source.row(y);
        const auto restored_row = restored.row(y);
        for (std::size_t x = 0; x < source.width(); ++x) {
            const auto offset = x * 8;
            for (std::size_t channel = 0; channel < 3; ++channel) {
                const auto source_value =
                    static_cast<int>(load_u16(source_row, offset + (channel * 2)));
                const auto restored_value =
                    static_cast<int>(load_u16(restored_row, offset + (channel * 2)));
                if (std::abs(source_value - restored_value) > 4096) {
                    return false;
                }
            }

            if (load_u16(source_row, offset + 6) != load_u16(restored_row, offset + 6)) {
                return false;
            }
        }
    }

    return true;
}

[[nodiscard]] DecodedImage make_profiled_rgb8_image(const std::vector<std::byte> &icc_data)
{
    return DecodedImage(
        make_pixels(PixelFormat::Rgb8, 8, 6), ImageFormat::Png, ColorProfile{.icc_data = icc_data});
}

[[nodiscard]] bool
has_exact_profile_after_jpeg_round_trip(const std::vector<std::byte> &profile_data)
{
    const auto  image = make_profiled_rgb8_image(profile_data);
    JpegEncoder encoder;
    const auto  encoded = encoder.encode(image, JpegEncodeOptions{});
    if (!encoded.succeeded()) {
        return false;
    }

    TemporaryEncodedFile output(".jpg");
    if (!output.write(encoded.value().data)) {
        return false;
    }

    JpegDecoder decoder;
    const auto  decoded = decoder.decode(output.path(), DecodeOptions{});
    return decoded.succeeded() && decoded.value().color_profile().has_value()
           && decoded.value().color_profile()->icc_data == profile_data;
}

[[nodiscard]] bool
has_exact_profile_after_png_round_trip(const std::vector<std::byte> &profile_data)
{
    const auto image = make_profiled_rgb8_image(profile_data);
    PngEncoder encoder;
    const auto encoded = encoder.encode(image, PngEncodeOptions{});
    if (!encoded.succeeded()) {
        return false;
    }

    TemporaryEncodedFile output(".png");
    if (!output.write(encoded.value().data)) {
        return false;
    }

    PngDecoder decoder;
    const auto decoded = decoder.decode(output.path(), DecodeOptions{});
    return decoded.succeeded() && decoded.value().color_profile().has_value()
           && decoded.value().color_profile()->icc_data == profile_data;
}

[[nodiscard]] bool encoders_embed_the_validated_output_profile()
{
    const auto profile = RgbColorProfile::from_rgb_color_space(RgbColorSpaceDefinition{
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
    return profile.succeeded()
           && has_exact_profile_after_jpeg_round_trip(profile.value().icc_data())
           && has_exact_profile_after_png_round_trip(profile.value().icc_data());
}

[[nodiscard]] bool encoders_embed_canonical_srgb_for_undeclared_pixels()
{
    const auto expected_srgb = RgbColorProfile::create_srgb();
    if (!expected_srgb.succeeded()) {
        return false;
    }

    DecodedImage image(std::move(make_pixels(PixelFormat::Rgb8, 5, 4)), ImageFormat::Jpeg);
    JpegEncoder  jpeg_encoder;
    PngEncoder   png_encoder;
    const auto   jpeg_encoded = jpeg_encoder.encode(image, JpegEncodeOptions{});
    const auto   png_encoded  = png_encoder.encode(image, PngEncodeOptions{});
    if (!jpeg_encoded.succeeded() || !png_encoded.succeeded()) {
        return false;
    }

    TemporaryEncodedFile jpeg_output(".jpg");
    TemporaryEncodedFile png_output(".png");
    if (!jpeg_output.write(jpeg_encoded.value().data)
        || !png_output.write(png_encoded.value().data)) {
        return false;
    }

    JpegDecoder jpeg_decoder;
    PngDecoder  png_decoder;
    const auto  jpeg_decoded = jpeg_decoder.decode(jpeg_output.path(), DecodeOptions{});
    const auto  png_decoded  = png_decoder.decode(png_output.path(), DecodeOptions{});
    return jpeg_decoded.succeeded() && png_decoded.succeeded()
           && jpeg_decoded.value().color_profile().has_value()
           && png_decoded.value().color_profile().has_value()
           && jpeg_decoded.value().color_profile()->icc_data == expected_srgb.value().icc_data()
           && png_decoded.value().color_profile()->icc_data == expected_srgb.value().icc_data();
}

} // namespace

int main(int argument_count, char *arguments[])
{
    if (argument_count != 2) {
        return 1;
    }

    const auto prophoto_profile_path = std::filesystem::u8path(arguments[1]);
    if (!profiles_are_validated_and_missing_profiles_default_to_srgb(prophoto_profile_path)) {
        return 2;
    }

    if (!creates_profiles_from_complete_png_chromaticities()) {
        return 3;
    }

    if (!transforms_rgba8_with_padding_and_preserves_alpha()) {
        return 4;
    }

    if (!transforms_rgba16_without_touching_padding()) {
        return 5;
    }

    if (!encoders_embed_the_validated_output_profile()) {
        return 6;
    }

    if (!encoders_embed_canonical_srgb_for_undeclared_pixels()) {
        return 7;
    }

    if (!validates_a_real_prophoto_rgb_profile(prophoto_profile_path)) {
        return 8;
    }

    if (!accepts_all_rendering_intents()) {
        return 9;
    }

    if (!rejects_transform_inputs_in_existing_order()) {
        return 10;
    }

    if (!rejects_apply_inputs_without_changing_pixels()) {
        return 11;
    }

    return 0;
}
