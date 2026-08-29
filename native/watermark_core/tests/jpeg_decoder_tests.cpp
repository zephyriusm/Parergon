#include <filesystem>
#include <string>
#include <utility>

#include "watermark_core/image_codec.h"
#include "watermark_core/jpeg_decoder.h"
#include "watermark_core/pixel_format.h"

namespace {

using watermark::core::DecodeOptions;
using watermark::core::DecodedImage;
using watermark::core::ImageErrorCode;
using watermark::core::ImageFormat;
using watermark::core::JpegDecoder;
using watermark::core::PixelFormat;

constexpr std::size_t k_fixture_width = 3712;
constexpr std::size_t k_fixture_height = 5568;

[[nodiscard]] bool decodes_the_project_jpeg_fixture(const std::filesystem::path& fixture_path) {
    JpegDecoder decoder;
    const DecodeOptions options;
    auto result = decoder.decode(fixture_path, options);
    if (!result.succeeded() || decoder.format() != ImageFormat::Jpeg) {
        return false;
    }

    DecodedImage image = std::move(result).take_value();
    if (image.source_format() != ImageFormat::Jpeg
        || image.pixels().format() != PixelFormat::Rgb8
        || image.pixels().width() != k_fixture_width
        || image.pixels().height() != k_fixture_height
        || image.pixels().row_stride() != image.pixels().tight_row_stride()
        || image.pixels().size_bytes()
            != image.pixels().row_stride() * image.pixels().height()
        || !image.color_profile().has_value()
        || image.color_profile()->icc_data.size() < 40
        || image.color_profile()->icc_data[36] != std::byte { 'a' }
        || image.color_profile()->icc_data[37] != std::byte { 'c' }
        || image.color_profile()->icc_data[38] != std::byte { 's' }
        || image.color_profile()->icc_data[39] != std::byte { 'p' }
        || !image.metadata().blocks.empty()) {
        return false;
    }

    const auto icc_first_byte = image.color_profile()->icc_data.front();
    DecodedImage moved_image(std::move(image));
    return image.pixels().is_empty()
        && moved_image.pixels().format() == PixelFormat::Rgb8
        && moved_image.color_profile().has_value()
        && moved_image.color_profile()->icc_data.front() == icc_first_byte;
}

[[nodiscard]] bool reports_a_missing_input_file(const std::filesystem::path& fixture_path) {
    JpegDecoder decoder;
    const auto missing_path = fixture_path.parent_path()
        / "watermark-core-phase83-file-does-not-exist.jpg";
    const auto result = decoder.decode(missing_path, DecodeOptions {});
    return !result.succeeded() && result.error().code == ImageErrorCode::ReadFailed;
}

[[nodiscard]] bool rejects_a_non_jpeg_input(const std::filesystem::path& png_path) {
    JpegDecoder decoder;
    const auto result = decoder.decode(png_path, DecodeOptions {});
    return !result.succeeded() && result.error().code == ImageErrorCode::InvalidImageData;
}

}  // namespace

int main(int argument_count, char* arguments[]) {
    if (argument_count != 3) {
        return 1;
    }

    const auto fixture_path = std::filesystem::u8path(arguments[1]);
    const auto png_path = std::filesystem::u8path(arguments[2]);
    if (!decodes_the_project_jpeg_fixture(fixture_path)) {
        return 2;
    }

    if (!reports_a_missing_input_file(fixture_path)) {
        return 3;
    }

    if (!rejects_a_non_jpeg_input(png_path)) {
        return 4;
    }

    return 0;
}
