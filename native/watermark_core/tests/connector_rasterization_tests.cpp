#include <array>
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <string>

#include "watermark_core/decoded_image.h"
#include "watermark_core/native_render_request.h"
#include "watermark_core/pixel_buffer.h"
#include "watermark_core/raster_frame_renderer.h"

namespace {

using watermark::core::DecodedImage;
using watermark::core::FrameSideType;
using watermark::core::ImageFormat;
using watermark::core::NativeArgbColor;
using watermark::core::NativeCompositionPlan;
using watermark::core::NativeConnectorInfoBarItem;
using watermark::core::NativeConnectorRenderKind;
using watermark::core::NativeContentPixelRect;
using watermark::core::NativeInfoBarPlan;
using watermark::core::PixelBuffer;
using watermark::core::PixelFormat;
using watermark::core::PixelRect;
using watermark::core::PixelSize;
using watermark::core::RasterFrameRenderer;
using watermark::core::ResolvedFrameSide;
using watermark::core::ResolvedLayout;

[[nodiscard]] PixelBuffer make_white_pixels(std::size_t width, std::size_t height)
{
    PixelBuffer pixels(width, height, PixelFormat::Rgb8);
    for (std::size_t y = 0; y < height; ++y) {
        auto row = pixels.row(y);
        for (std::size_t x = 0; x < width; ++x) {
            const auto offset = x * 3;
            row[offset]       = std::byte{255};
            row[offset + 1]   = std::byte{255};
            row[offset + 2]   = std::byte{255};
        }
    }

    return pixels;
}

[[nodiscard]] ResolvedFrameSide make_none()
{
    return ResolvedFrameSide{
        .type   = FrameSideType::None,
        .bounds = PixelRect{},
    };
}

[[nodiscard]] std::array<unsigned char, 3>
pixel_at(const PixelBuffer &pixels, std::size_t x, std::size_t y)
{
    const auto row    = pixels.row(y);
    const auto offset = x * 3;
    return {
        std::to_integer<unsigned char>(row[offset]),
        std::to_integer<unsigned char>(row[offset + 1]),
        std::to_integer<unsigned char>(row[offset + 2]),
    };
}

[[nodiscard]] bool renders_primitive_and_glyph_connectors(const std::string &font_path)
{
    DecodedImage          source(make_white_pixels(100, 30), ImageFormat::Png);
    NativeCompositionPlan composition{
        .layout =
            ResolvedLayout{
                .canvas_size  = PixelSize{.width = 100, .height = 80},
                .image_bounds = PixelRect{.x = 0, .y = 0, .width = 100, .height = 30},
                .top          = make_none(),
                .right        = make_none(),
                .bottom =
                    ResolvedFrameSide{
                        .type        = FrameSideType::InfoBar,
                        .bounds      = PixelRect{.x = 0, .y = 30, .width = 100, .height = 50},
                        .info_bar_id = "frame.bottom",
                    },
                .left     = make_none(),
                .overlays = {},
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
                    .items =
                        {
                            NativeConnectorInfoBarItem{
                                .id = "separator",
                                .bounds =
                                    NativeContentPixelRect{
                                        .x      = 45.0,
                                        .y      = 35.0,
                                        .width  = 2.0,
                                        .height = 35.0,
                                    },
                                .clip_bounds =
                                    NativeContentPixelRect{
                                        .x      = 0.0,
                                        .y      = 30.0,
                                        .width  = 100.0,
                                        .height = 50.0,
                                    },
                                .render_kind = NativeConnectorRenderKind::PrimitiveVerticalLine,
                                .color =
                                    NativeArgbColor{
                                        .alpha = 255,
                                        .red   = 210,
                                        .green = 30,
                                        .blue  = 40,
                                    },
                            },
                            NativeConnectorInfoBarItem{
                                .id = "glyph",
                                .bounds =
                                    NativeContentPixelRect{
                                        .x      = 55.0,
                                        .y      = 35.0,
                                        .width  = 30.0,
                                        .height = 30.0,
                                    },
                                .clip_bounds =
                                    NativeContentPixelRect{
                                        .x      = 0.0,
                                        .y      = 30.0,
                                        .width  = 100.0,
                                        .height = 50.0,
                                    },
                                .render_kind = NativeConnectorRenderKind::Glyph,
                                .color =
                                    NativeArgbColor{
                                        .alpha = 255,
                                        .red   = 25,
                                        .green = 30,
                                        .blue  = 35,
                                    },
                                .symbol       = "+",
                                .font_path    = font_path,
                                .font_size_px = 30.0,
                            },
                        },
                },
            },
    };

    watermark::core::InfoBarTextRenderDiagnostics diagnostics;
    RasterFrameRenderer                           renderer;
    const auto result = renderer.render(source, composition, &diagnostics);
    if (!result.succeeded() || !diagnostics.warnings.empty()) {
        return false;
    }

    const auto &pixels    = result.value().pixels();
    const auto  separator = pixel_at(pixels, 45, 40);
    if (separator[0] < 180 || separator[1] > 80 || separator[2] > 90) {
        return false;
    }

    bool glyph_changed = false;
    for (std::size_t y = 35; y < 65; ++y) {
        for (std::size_t x = 55; x < 85; ++x) {
            const auto pixel = pixel_at(pixels, x, y);
            if (pixel != std::array<unsigned char, 3>{255, 255, 255}) {
                glyph_changed = true;
                break;
            }
        }
        if (glyph_changed) {
            break;
        }
    }

    return glyph_changed && pixel_at(pixels, 10, 40) == std::array<unsigned char, 3>{255, 255, 255};
}

} // namespace

int main(int argument_count, char *arguments[])
{
    if (argument_count != 2) {
        return 1;
    }

    const std::string font_path(arguments[1]);
    if (!std::filesystem::exists(std::filesystem::u8path(font_path))) {
        return 2;
    }

    return renders_primitive_and_glyph_connectors(font_path) ? 0 : 3;
}
