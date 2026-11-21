#include <cstddef>
#include <filesystem>
#include <utility>

#include "watermark_core/pixel_format.h"
#include "watermark_core/png_decoder.h"

namespace {

using watermark::core::DecodeOptions;
using watermark::core::ImageFormat;
using watermark::core::PixelFormat;
using watermark::core::PngDecoder;

constexpr std::size_t k_fixture_width  = 7008;
constexpr std::size_t k_fixture_height = 4672;

[[nodiscard]] bool has_icc_signature(const watermark::core::DecodedImage &image)
{
    return image.color_profile().has_value() && image.color_profile()->icc_data.size() >= 40
           && image.color_profile()->icc_data[36] == std::byte{'a'}
           && image.color_profile()->icc_data[37] == std::byte{'c'}
           && image.color_profile()->icc_data[38] == std::byte{'s'}
           && image.color_profile()->icc_data[39] == std::byte{'p'};
}

} // namespace

#if defined(_WIN32)
int wmain(int argument_count, wchar_t *arguments[])
{
    if (argument_count != 2) {
        return 1;
    }

    PngDecoder decoder;
    auto       result = decoder.decode(std::filesystem::path(arguments[1]), DecodeOptions{});
#else
int main(int argument_count, char *arguments[])
{
    if (argument_count != 2) {
        return 1;
    }

    PngDecoder decoder;
    auto       result = decoder.decode(std::filesystem::u8path(arguments[1]), DecodeOptions{});
#endif
    if (!result.succeeded()) {
        return 2;
    }

    const auto image = std::move(result).take_value();
    return image.source_format() == ImageFormat::Png
                   && image.pixels().format() == PixelFormat::Rgb16
                   && image.pixels().width() == k_fixture_width
                   && image.pixels().height() == k_fixture_height
                   && image.pixels().row_stride() == image.pixels().tight_row_stride()
                   && has_icc_signature(image) && image.metadata().blocks.empty()
               ? 0
               : 3;
}
