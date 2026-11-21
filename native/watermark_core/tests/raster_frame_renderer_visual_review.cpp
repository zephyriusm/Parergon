#include <algorithm>
#include <cctype>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <limits>
#include <string>
#include <string_view>
#include <system_error>
#include <utility>
#include <vector>

#include "watermark_core/decoded_image.h"
#include "watermark_core/jpeg_decoder.h"
#include "watermark_core/jpeg_encoder.h"
#include "watermark_core/native_render_request.h"
#include "watermark_core/png_decoder.h"
#include "watermark_core/png_encoder.h"
#include "watermark_core/raster_frame_renderer.h"

namespace {

using watermark::core::DecodedImage;
using watermark::core::DecodeOptions;
using watermark::core::FrameSideType;
using watermark::core::ImageFormat;
using watermark::core::JpegDecoder;
using watermark::core::JpegEncodeOptions;
using watermark::core::JpegEncoder;
using watermark::core::NativeArgbColor;
using watermark::core::NativeCompositionPlan;
using watermark::core::NativeInfoBarPlan;
using watermark::core::PngDecoder;
using watermark::core::PngEncodeOptions;
using watermark::core::PngEncoder;
using watermark::core::RasterFrameRenderer;
using watermark::core::SrgbRgbaColor;

constexpr SrgbRgbaColor k_frame_white{
    .red   = 255,
    .green = 255,
    .blue  = 255,
    .alpha = 255,
};

[[nodiscard]] bool write_binary_file(const std::filesystem::path  &path,
                                     const std::vector<std::byte> &data)
{
    std::error_code error;
    if (std::filesystem::exists(path, error) || error) {
        return false;
    }

    std::ofstream output(path, std::ios::binary | std::ios::trunc);
    if (!output) {
        return false;
    }

    output.write(reinterpret_cast<const char *>(data.data()),
                 static_cast<std::streamsize>(data.size()));
    return static_cast<bool>(output);
}

[[nodiscard]] std::string make_safe_file_label(const std::filesystem::path &path)
{
    std::string result;
    for (const auto character : path.stem().string()) {
        const auto unsigned_character = static_cast<unsigned char>(character);
        if (std::isalnum(unsigned_character)) {
            result += static_cast<char>(std::tolower(unsigned_character));
        } else if (!result.empty() && result.back() != '-') {
            result += '-';
        }
    }

    while (!result.empty() && result.back() == '-') {
        result.pop_back();
    }

    return result.empty() ? "image" : result;
}

[[nodiscard]] std::string lower_ascii(std::string value)
{
    std::transform(value.begin(), value.end(), value.begin(), [](unsigned char character) {
        return static_cast<char>(std::tolower(character));
    });
    return value;
}

[[nodiscard]] watermark::core::ImageResult<DecodedImage>
decode_image(const std::filesystem::path &path)
{
    const auto extension = lower_ascii(path.extension().string());
    if (extension == ".jpg" || extension == ".jpeg") {
        JpegDecoder decoder;
        return decoder.decode(path, DecodeOptions{});
    }

    if (extension == ".png") {
        PngDecoder decoder;
        return decoder.decode(path, DecodeOptions{});
    }

    return watermark::core::ImageResult<DecodedImage>::failure(watermark::core::ImageError{
        .code    = watermark::core::ImageErrorCode::UnsupportedFormat,
        .message = "Visual review accepts only .jpg, .jpeg, and .png inputs.",
    });
}

[[nodiscard]] NativeCompositionPlan make_review_composition(const DecodedImage &image)
{
    const auto width  = image.pixels().width();
    const auto height = image.pixels().height();
    if (width == 0 || height == 0 || width > std::numeric_limits<std::uint32_t>::max()
        || height > std::numeric_limits<std::uint32_t>::max()) {
        return NativeCompositionPlan{};
    }

    // This tool deliberately mirrors the v5 Managed geometry boundary: border
    // thickness uses the long edge, while the bottom InfoBar thickness uses its
    // vertical axis. Native receives only the final physical rectangles.
    const auto long_edge = std::max(width, height);
    const auto border    = std::max<std::uint64_t>(
        1, static_cast<std::uint64_t>(std::llround(static_cast<double>(long_edge) * 0.02)));
    const auto info_bar_height = std::max<std::uint64_t>(
        1, static_cast<std::uint64_t>(std::llround(static_cast<double>(height) * 0.14)));
    const auto canvas_width  = static_cast<std::uint64_t>(width) + (border * 2);
    const auto canvas_height = static_cast<std::uint64_t>(height) + border + info_bar_height;
    if (canvas_width > std::numeric_limits<std::uint32_t>::max()
        || canvas_height > std::numeric_limits<std::uint32_t>::max()) {
        return NativeCompositionPlan{};
    }

    const auto physical_width           = static_cast<std::uint32_t>(width);
    const auto physical_height          = static_cast<std::uint32_t>(height);
    const auto physical_border          = static_cast<std::uint32_t>(border);
    const auto physical_info_bar_height = static_cast<std::uint32_t>(info_bar_height);
    const auto physical_canvas_width    = static_cast<std::uint32_t>(canvas_width);
    const auto physical_canvas_height   = static_cast<std::uint32_t>(canvas_height);

    return NativeCompositionPlan{
        .layout =
            {
                .canvas_size =
                    {
                        .width  = physical_canvas_width,
                        .height = physical_canvas_height,
                    },
                .image_bounds =
                    {
                        .x      = physical_border,
                        .y      = physical_border,
                        .width  = physical_width,
                        .height = physical_height,
                    },
                .top =
                    {
                        .type = FrameSideType::Border,
                        .bounds =
                            {
                                .x      = 0,
                                .y      = 0,
                                .width  = physical_canvas_width,
                                .height = physical_border,
                            },
                        .color = k_frame_white,
                    },
                .right =
                    {
                        .type = FrameSideType::Border,
                        .bounds =
                            {
                                .x = static_cast<std::int64_t>(physical_border) + physical_width,
                                .y = 0,
                                .width  = physical_border,
                                .height = physical_canvas_height,
                            },
                        .color = k_frame_white,
                    },
                .bottom =
                    {
                        .type = FrameSideType::InfoBar,
                        .bounds =
                            {
                                .x = physical_border,
                                .y = static_cast<std::int64_t>(physical_border) + physical_height,
                                .width  = physical_width,
                                .height = physical_info_bar_height,
                            },
                        .info_bar_id = "frame.bottom",
                    },
                .left =
                    {
                        .type = FrameSideType::Border,
                        .bounds =
                            {
                                .x      = 0,
                                .y      = 0,
                                .width  = physical_border,
                                .height = physical_canvas_height,
                            },
                        .color = k_frame_white,
                    },
            },
        .info_bars =
            {
                NativeInfoBarPlan{
                    .id = "frame.bottom",
                    .background_color =
                        NativeArgbColor{
                            .alpha = 255,
                            .red   = 255,
                            .green = 255,
                            .blue  = 255,
                        },
                },
            },
    };
}

[[nodiscard]] bool create_review_image(const std::filesystem::path &input_path,
                                       const std::filesystem::path &output_directory)
{
    auto source = decode_image(input_path);
    if (!source.succeeded()) {
        std::cerr << "Cannot decode " << input_path.string() << ": " << source.error().message
                  << '\n';
        return false;
    }

    auto composition = make_review_composition(source.value());
    if (composition.layout.canvas_size.width == 0 || composition.layout.canvas_size.height == 0) {
        std::cerr << "Cannot resolve a review layout for " << input_path.string() << ".\n";
        return false;
    }

    RasterFrameRenderer renderer;
    auto                rendered = renderer.render(source.value(), composition);
    if (!rendered.succeeded()) {
        std::cerr << "Cannot render " << input_path.string() << ": " << rendered.error().message
                  << '\n';
        return false;
    }

    const auto output_format = source.value().source_format();
    const auto filename      = make_safe_file_label(input_path) + "-native-frame"
                          + (output_format == ImageFormat::Jpeg ? ".jpg" : ".png");
    const auto output_path = output_directory / filename;
    if (output_format == ImageFormat::Jpeg) {
        auto jpeg_input = watermark::core::prepare_for_jpeg(rendered.value());
        if (!jpeg_input.succeeded()) {
            std::cerr << "Cannot prepare JPEG output for " << input_path.string() << ": "
                      << jpeg_input.error().message << '\n';
            return false;
        }

        JpegEncoder encoder;
        const auto  encoded = encoder.encode(jpeg_input.value(), JpegEncodeOptions{.quality = 95});
        if (!encoded.succeeded() || !write_binary_file(output_path, encoded.value().data)) {
            std::cerr << "Cannot encode or safely write " << output_path.string() << ".\n";
            return false;
        }
    } else {
        PngEncoder encoder;
        const auto encoded =
            encoder.encode(rendered.value(),
                           PngEncodeOptions{
                               .output_bit_depth     = watermark::core::PngOutputBitDepth::Eight,
                               .dither_16bit_to_8bit = true,
                           });
        if (!encoded.succeeded() || !write_binary_file(output_path, encoded.value().data)) {
            std::cerr << "Cannot encode or safely write " << output_path.string() << ".\n";
            return false;
        }
    }

    std::cout << output_path.string() << '\n';
    return true;
}

} // namespace

int main(int argument_count, char *arguments[])
{
    if (argument_count < 3) {
        std::cerr << "Usage: raster_frame_renderer_visual_review <new-output-directory> "
                  << "<input.jpg|input.png> [input.jpg|input.png ...]\n";
        return 1;
    }

    const auto      output_directory = std::filesystem::u8path(arguments[1]);
    std::error_code error;
    if (std::filesystem::exists(output_directory, error)) {
        if (error || !std::filesystem::is_directory(output_directory, error) || error
            || !std::filesystem::is_empty(output_directory, error) || error) {
            std::cerr
                << "Review output directory must be new or empty to avoid overwriting files.\n";
            return 2;
        }
    } else if (error || !std::filesystem::create_directories(output_directory, error) || error) {
        std::cerr << "Cannot create review output directory: " << error.message() << '\n';
        return 2;
    }

    for (int index = 2; index < argument_count; ++index) {
        if (!create_review_image(std::filesystem::u8path(arguments[index]), output_directory)) {
            return 3;
        }
    }

    return 0;
}
