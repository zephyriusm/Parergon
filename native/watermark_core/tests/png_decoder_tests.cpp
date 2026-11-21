#include <cstddef>
#include <filesystem>
#include <string>
#include <utility>

#include "watermark_core/color_management.h"
#include "watermark_core/image_codec.h"
#include "watermark_core/pixel_format.h"
#include "watermark_core/png_decoder.h"

namespace {

using watermark::core::DecodedImage;
using watermark::core::DecodeOptions;
using watermark::core::ImageErrorCode;
using watermark::core::ImageFormat;
using watermark::core::PixelFormat;
using watermark::core::PngDecoder;
using watermark::core::RgbColorProfile;

constexpr std::size_t k_project_rgb16_width  = 1848;
constexpr std::size_t k_project_rgb16_height = 1386;

[[nodiscard]] bool has_icc_signature(const DecodedImage &image)
{
    return image.color_profile().has_value() && image.color_profile()->icc_data.size() >= 40
           && image.color_profile()->icc_data[36] == std::byte{'a'}
           && image.color_profile()->icc_data[37] == std::byte{'c'}
           && image.color_profile()->icc_data[38] == std::byte{'s'}
           && image.color_profile()->icc_data[39] == std::byte{'p'};
}

[[nodiscard]] bool has_tight_storage(const DecodedImage &image)
{
    return image.pixels().row_stride() == image.pixels().tight_row_stride()
           && image.pixels().size_bytes() == image.pixels().row_stride() * image.pixels().height();
}

[[nodiscard]] bool decodes_project_rgb16_png(const std::filesystem::path &fixture_path)
{
    PngDecoder decoder;
    auto       result = decoder.decode(fixture_path, DecodeOptions{});
    if (!result.succeeded() || decoder.format() != ImageFormat::Png) {
        return false;
    }

    DecodedImage image = std::move(result).take_value();
    if (!has_icc_signature(image)) {
        return false;
    }

    const auto   icc_first_byte = image.color_profile()->icc_data.front();
    DecodedImage moved_image(std::move(image));
    return moved_image.source_format() == ImageFormat::Png
           && moved_image.pixels().format() == PixelFormat::Rgb16
           && moved_image.pixels().width() == k_project_rgb16_width
           && moved_image.pixels().height() == k_project_rgb16_height
           && has_tight_storage(moved_image) && has_icc_signature(moved_image)
           && moved_image.color_profile()->icc_data.front() == icc_first_byte
           && moved_image.metadata().blocks.empty();
}

[[nodiscard]] bool decodes_palette_with_transparency(const std::filesystem::path &fixture_path)
{
    PngDecoder decoder;
    auto       result = decoder.decode(fixture_path, DecodeOptions{});
    if (!result.succeeded()) {
        return false;
    }

    const auto image = std::move(result).take_value();
    return image.source_format() == ImageFormat::Png
           && image.pixels().format() == PixelFormat::Rgba8 && has_tight_storage(image)
           && !image.pixels().is_empty() && !image.color_profile().has_value();
}

[[nodiscard]] bool decodes_project_standard_rgb16_png(const std::filesystem::path &fixture_path)
{
    PngDecoder decoder;
    auto       result = decoder.decode(fixture_path, DecodeOptions{});
    if (!result.succeeded()) {
        return false;
    }

    const auto image = std::move(result).take_value();
    return image.source_format() == ImageFormat::Png
           && image.pixels().format() == PixelFormat::Rgb16
           && image.pixels().width() == k_project_rgb16_width
           && image.pixels().height() == k_project_rgb16_height && has_tight_storage(image)
           && image.metadata().blocks.empty();
}

[[nodiscard]] bool decodes_gray_alpha_16bit(const std::filesystem::path &fixture_path)
{
    PngDecoder decoder;
    auto       result = decoder.decode(fixture_path, DecodeOptions{});
    if (!result.succeeded()) {
        return false;
    }

    const auto image = std::move(result).take_value();
    return image.source_format() == ImageFormat::Png
           && image.pixels().format() == PixelFormat::Rgba16 && has_tight_storage(image)
           && !image.pixels().is_empty();
}

[[nodiscard]] bool decodes_interlaced_rgba_16bit(const std::filesystem::path &fixture_path)
{
    PngDecoder decoder;
    auto       result = decoder.decode(fixture_path, DecodeOptions{});
    if (!result.succeeded()) {
        return false;
    }

    const auto image = std::move(result).take_value();
    return image.source_format() == ImageFormat::Png
           && image.pixels().format() == PixelFormat::Rgba16 && has_tight_storage(image)
           && !image.pixels().is_empty();
}

[[nodiscard]] bool resolves_srgb_chunk_to_a_valid_profile(const std::filesystem::path &fixture_path)
{
    PngDecoder decoder;
    const auto result = decoder.decode(fixture_path, DecodeOptions{});
    if (!result.succeeded() || !result.value().color_profile().has_value()) {
        return false;
    }

    const auto profile = RgbColorProfile::from_icc_bytes(result.value().color_profile()->icc_data);
    return profile.succeeded() && result.value().pixels().format() == PixelFormat::Rgb8;
}

[[nodiscard]] bool
resolves_complete_gamma_chromaticities_to_a_valid_profile(const std::filesystem::path &fixture_path)
{
    PngDecoder decoder;
    const auto result = decoder.decode(fixture_path, DecodeOptions{});
    if (!result.succeeded() || !result.value().color_profile().has_value()) {
        return false;
    }

    const auto profile = RgbColorProfile::from_icc_bytes(result.value().color_profile()->icc_data);
    return profile.succeeded() && result.value().pixels().format() == PixelFormat::Rgb8;
}

[[nodiscard]] bool reports_a_missing_input_file(const std::filesystem::path &fixture_path)
{
    PngDecoder decoder;
    const auto missing_path =
        fixture_path.parent_path() / "watermark-core-phase84-file-does-not-exist.png";
    const auto result = decoder.decode(missing_path, DecodeOptions{});
    return !result.succeeded() && result.error().code == ImageErrorCode::ReadFailed;
}

[[nodiscard]] bool rejects_a_non_png_input(const std::filesystem::path &jpeg_path)
{
    PngDecoder decoder;
    const auto result = decoder.decode(jpeg_path, DecodeOptions{});
    return !result.succeeded() && result.error().code == ImageErrorCode::InvalidImageData;
}

} // namespace

int main(int argument_count, char *arguments[])
{
    if (argument_count != 9) {
        return 1;
    }

    const auto rgb16_fixture                = std::filesystem::u8path(arguments[1]);
    const auto standard_rgb16_fixture       = std::filesystem::u8path(arguments[2]);
    const auto jpeg_fixture                 = std::filesystem::u8path(arguments[3]);
    const auto palette_fixture              = std::filesystem::u8path(arguments[4]);
    const auto gray_alpha_fixture           = std::filesystem::u8path(arguments[5]);
    const auto interlaced_fixture           = std::filesystem::u8path(arguments[6]);
    const auto srgb_fixture                 = std::filesystem::u8path(arguments[7]);
    const auto gamma_chromaticities_fixture = std::filesystem::u8path(arguments[8]);

    if (!decodes_project_rgb16_png(rgb16_fixture)) {
        return 2;
    }

    if (!decodes_palette_with_transparency(palette_fixture)) {
        return 3;
    }

    if (!decodes_project_standard_rgb16_png(standard_rgb16_fixture)) {
        return 4;
    }

    if (!decodes_gray_alpha_16bit(gray_alpha_fixture)) {
        return 5;
    }

    if (!decodes_interlaced_rgba_16bit(interlaced_fixture)) {
        return 6;
    }

    if (!reports_a_missing_input_file(rgb16_fixture)) {
        return 7;
    }

    if (!rejects_a_non_png_input(jpeg_fixture)) {
        return 8;
    }

    if (!resolves_srgb_chunk_to_a_valid_profile(srgb_fixture)) {
        return 9;
    }

    if (!resolves_complete_gamma_chromaticities_to_a_valid_profile(gamma_chromaticities_fixture)) {
        return 10;
    }

    return 0;
}
