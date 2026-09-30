#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <optional>
#include <string>

#include "watermark_core/decoded_image.h"
#include "watermark_core/native_render_request.h"
#include "watermark_core/png_encoder.h"
#include "watermark_core/raster_frame_renderer.h"

namespace {

using watermark::core::DecodedImage;
using watermark::core::FrameSideType;
using watermark::core::ImageFormat;
using watermark::core::NativeArgbColor;
using watermark::core::NativeCompositionPlan;
using watermark::core::NativeContentPixelRect;
using watermark::core::NativeInfoBarItem;
using watermark::core::NativeInfoBarPlan;
using watermark::core::NativeLogoFormat;
using watermark::core::NativeLogoInfoBarItem;
using watermark::core::NativeLogoIntrinsicSize;
using watermark::core::NativeResolvedLogo;
using watermark::core::PixelBuffer;
using watermark::core::PixelFormat;
using watermark::core::PixelRect;
using watermark::core::PixelSize;
using watermark::core::RasterFrameRenderer;
using watermark::core::ResolvedFrameSide;
using watermark::core::ResolvedLayout;
using watermark::core::ResolvedOverlay;

[[nodiscard]] ResolvedFrameSide make_none() {
    return ResolvedFrameSide {
        .type = FrameSideType::None,
        .bounds = PixelRect {},
    };
}

[[nodiscard]] DecodedImage make_white_source() {
    PixelBuffer pixels(4, 4, PixelFormat::Rgb8);
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        std::fill(pixels.row(y).begin(), pixels.row(y).end(), std::byte { 255 });
    }

    return DecodedImage(std::move(pixels), ImageFormat::Png);
}

[[nodiscard]] NativeCompositionPlan make_logo_plan(NativeLogoInfoBarItem logo) {
    return NativeCompositionPlan {
        .layout = ResolvedLayout {
            .canvas_size = PixelSize { .width = 20, .height = 20 },
            .image_bounds = PixelRect { .x = 0, .y = 0, .width = 4, .height = 4 },
            .top = make_none(),
            .right = make_none(),
            .bottom = make_none(),
            .left = make_none(),
            .overlays = {
                ResolvedOverlay {
                    .id = "logo-overlay",
                    .bounds = PixelRect { .x = 0, .y = 0, .width = 20, .height = 20 },
                    .info_bar_id = "overlay.logo",
                },
            },
        },
        .info_bars = {
            NativeInfoBarPlan {
                .id = "overlay.logo",
                .items = { NativeInfoBarItem(std::move(logo)) },
            },
        },
    };
}

[[nodiscard]] std::array<unsigned char, 3> rgb_at(
    const DecodedImage& image,
    std::size_t x,
    std::size_t y) {
    const auto row = image.pixels().row(y);
    const auto offset = x * 3;
    return {
        std::to_integer<unsigned char>(row[offset]),
        std::to_integer<unsigned char>(row[offset + 1]),
        std::to_integer<unsigned char>(row[offset + 2]),
    };
}

[[nodiscard]] bool is_not_white(std::array<unsigned char, 3> value) {
    return value[0] < 250 || value[1] < 250 || value[2] < 250;
}

[[nodiscard]] bool renders_registered_png_logo(const std::filesystem::path& png_path) {
    NativeLogoInfoBarItem logo {
        .id = "primary-logo",
        .bounds = NativeContentPixelRect { .x = 4, .y = 5, .width = 10, .height = 10 },
        .clip_bounds = NativeContentPixelRect { .x = 0, .y = 0, .width = 20, .height = 20 },
        .logo = NativeResolvedLogo {
            .asset_id = "brand.nikon",
            .resource_path = png_path.string(),
            .format = NativeLogoFormat::Png,
            .intrinsic_size = NativeLogoIntrinsicSize { .width_px = 2500.0, .height_px = 2500.0 },
        },
    };

    RasterFrameRenderer renderer;
    const auto result = renderer.render(make_white_source(), make_logo_plan(std::move(logo)));
    if (!result.succeeded()) {
        return false;
    }

    for (std::size_t y = 5; y < 15; ++y) {
        for (std::size_t x = 4; x < 14; ++x) {
            if (is_not_white(rgb_at(result.value(), x, y))) {
                return true;
            }
        }
    }

    return false;
}

[[nodiscard]] bool rasterizes_and_clips_svg_logo(const std::filesystem::path& svg_path) {
    NativeLogoInfoBarItem logo {
        .id = "secondary-logo",
        .bounds = NativeContentPixelRect { .x = 2, .y = 6, .width = 12, .height = 4 },
        .clip_bounds = NativeContentPixelRect { .x = 5, .y = 6, .width = 9, .height = 4 },
        .logo = NativeResolvedLogo {
            .asset_id = "fixture.svg",
            .resource_path = svg_path.string(),
            .format = NativeLogoFormat::Svg,
            .intrinsic_size = NativeLogoIntrinsicSize { .width_px = 120.0, .height_px = 40.0 },
        },
    };

    RasterFrameRenderer renderer;
    const auto result = renderer.render(make_white_source(), make_logo_plan(std::move(logo)));
    if (!result.succeeded()) {
        return false;
    }

    return !is_not_white(rgb_at(result.value(), 3, 7))
        && is_not_white(rgb_at(result.value(), 7, 7));
}

[[nodiscard]] bool applies_an_srgb_tint_to_svg_logo(const std::filesystem::path& svg_path) {
    NativeLogoInfoBarItem logo {
        .id = "tinted-svg",
        .bounds = NativeContentPixelRect { .x = 2, .y = 6, .width = 12, .height = 4 },
        .clip_bounds = NativeContentPixelRect { .x = 2, .y = 6, .width = 12, .height = 4 },
        .logo = NativeResolvedLogo {
            .asset_id = "fixture.svg",
            .resource_path = svg_path.string(),
            .format = NativeLogoFormat::Svg,
            .intrinsic_size = NativeLogoIntrinsicSize { .width_px = 120.0, .height_px = 40.0 },
            .tint_color = NativeArgbColor { .alpha = 255, .red = 32, .green = 144, .blue = 224 },
        },
    };

    RasterFrameRenderer renderer;
    const auto result = renderer.render(make_white_source(), make_logo_plan(std::move(logo)));
    if (!result.succeeded()) {
        return false;
    }

    const auto center = rgb_at(result.value(), 8, 8);
    return center[0] >= 28 && center[0] <= 36
        && center[1] >= 140 && center[1] <= 148
        && center[2] >= 220 && center[2] <= 228;
}

// A temporary PNG logo fixture that is removed on destruction.
class TemporaryPngLogo {
public:
    explicit TemporaryPngLogo(std::string name)
        : _path(std::filesystem::temp_directory_path() / name) {
    }

    ~TemporaryPngLogo() {
        std::error_code ignored;
        std::filesystem::remove(_path, ignored);
    }

    [[nodiscard]] const std::filesystem::path& path() const noexcept {
        return _path;
    }

    [[nodiscard]] bool write(const DecodedImage& image) {
        watermark::core::PngEncoder encoder;
        const auto encoded = encoder.encode(image, watermark::core::PngEncodeOptions {});
        if (!encoded.succeeded()) {
            return false;
        }

        std::ofstream output(_path, std::ios::binary);
        if (!output) {
            return false;
        }

        const auto& bytes = encoded.value().data;
        output.write(
            reinterpret_cast<const char*>(bytes.data()),
            static_cast<std::streamsize>(bytes.size()));
        return static_cast<bool>(output);
    }

private:
    std::filesystem::path _path;
};

[[nodiscard]] DecodedImage make_white_canvas(
    PixelSize size,
    PixelFormat format = PixelFormat::Rgb8) {
    PixelBuffer pixels(size.width, size.height, format);
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        std::fill(pixels.row(y).begin(), pixels.row(y).end(), std::byte { 255 });
    }

    return DecodedImage(std::move(pixels), ImageFormat::Png);
}

[[nodiscard]] NativeCompositionPlan make_logo_plan_full_canvas(
    NativeLogoInfoBarItem logo,
    PixelSize canvas_size) {
    return NativeCompositionPlan {
        .layout = ResolvedLayout {
            .canvas_size = canvas_size,
            .image_bounds = PixelRect {
                .x = 0,
                .y = 0,
                .width = canvas_size.width,
                .height = canvas_size.height,
            },
            .top = make_none(),
            .right = make_none(),
            .bottom = make_none(),
            .left = make_none(),
            .overlays = {
                ResolvedOverlay {
                    .id = "logo-overlay",
                    .bounds = PixelRect {
                        .x = 0,
                        .y = 0,
                        .width = canvas_size.width,
                        .height = canvas_size.height,
                    },
                    .info_bar_id = "overlay.logo",
                },
            },
        },
        .info_bars = {
            NativeInfoBarPlan {
                .id = "overlay.logo",
                .items = { NativeInfoBarItem(std::move(logo)) },
            },
        },
    };
}

[[nodiscard]] std::optional<DecodedImage> render_logo_over_white(
    const std::filesystem::path& logo_path,
    NativeLogoIntrinsicSize intrinsic,
    PixelSize target_size,
    PixelFormat canvas_format = PixelFormat::Rgb8) {
    NativeLogoInfoBarItem logo {
        .id = "test-logo",
        .bounds = NativeContentPixelRect {
            .x = 0,
            .y = 0,
            .width = static_cast<double>(target_size.width),
            .height = static_cast<double>(target_size.height),
        },
        .clip_bounds = NativeContentPixelRect {
            .x = 0,
            .y = 0,
            .width = static_cast<double>(target_size.width),
            .height = static_cast<double>(target_size.height),
        },
        .logo = NativeResolvedLogo {
            .asset_id = "test.logo",
            .resource_path = logo_path.string(),
            .format = NativeLogoFormat::Png,
            .intrinsic_size = intrinsic,
        },
    };

    RasterFrameRenderer renderer;
    auto result = renderer.render(
        make_white_canvas(target_size, canvas_format),
        make_logo_plan_full_canvas(std::move(logo), target_size));
    if (!result.succeeded()) {
        return std::nullopt;
    }

    return std::move(result).take_value();
}

[[nodiscard]] std::uint16_t rgb16_channel_at(
    const DecodedImage& image,
    std::size_t x,
    std::size_t y,
    std::size_t channel) {
    const auto row = image.pixels().row(y);
    const auto offset = x * 6 + channel * 2;
    std::uint16_t sample = 0;
    std::memcpy(&sample, row.data() + offset, sizeof(sample));
    return sample;
}

[[nodiscard]] bool area_average_preserves_constant_8_bit_color() {
    PixelBuffer pixels(64, 64, PixelFormat::Rgb8);
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            const auto row = pixels.row(y);
            row[x * 3] = std::byte { 127 };
            row[x * 3 + 1] = std::byte { 127 };
            row[x * 3 + 2] = std::byte { 127 };
        }
    }

    TemporaryPngLogo logo("watermark_logo_test_constant.png");
    if (!logo.write(DecodedImage(std::move(pixels), ImageFormat::Png))) {
        return false;
    }

    const auto rendered = render_logo_over_white(
        logo.path(),
        NativeLogoIntrinsicSize { .width_px = 64.0, .height_px = 64.0 },
        PixelSize { .width = 8, .height = 8 });
    if (!rendered.has_value()) {
        return false;
    }

    for (std::size_t y = 0; y < 8; ++y) {
        for (std::size_t x = 0; x < 8; ++x) {
            const auto rgb = rgb_at(rendered.value(), x, y);
            if (rgb[0] < 125 || rgb[0] > 129
                || rgb[1] < 125 || rgb[1] > 129
                || rgb[2] < 125 || rgb[2] > 129) {
                return false;
            }
        }
    }

    return true;
}

[[nodiscard]] bool area_average_approaches_checkerboard_mean() {
    PixelBuffer pixels(64, 64, PixelFormat::Rgb8);
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            const auto value = ((x + y) % 2 == 0) ? 255 : 0;
            const auto row = pixels.row(y);
            row[x * 3] = std::byte { static_cast<unsigned char>(value) };
            row[x * 3 + 1] = std::byte { static_cast<unsigned char>(value) };
            row[x * 3 + 2] = std::byte { static_cast<unsigned char>(value) };
        }
    }

    TemporaryPngLogo logo("watermark_logo_test_checkerboard.png");
    if (!logo.write(DecodedImage(std::move(pixels), ImageFormat::Png))) {
        return false;
    }

    const auto rendered = render_logo_over_white(
        logo.path(),
        NativeLogoIntrinsicSize { .width_px = 64.0, .height_px = 64.0 },
        PixelSize { .width = 2, .height = 2 });
    if (!rendered.has_value()) {
        return false;
    }

    for (std::size_t y = 0; y < 2; ++y) {
        for (std::size_t x = 0; x < 2; ++x) {
            const auto rgb = rgb_at(rendered.value(), x, y);
            if (rgb[0] < 124 || rgb[0] > 132
                || rgb[1] < 124 || rgb[1] > 132
                || rgb[2] < 124 || rgb[2] > 132) {
                return false;
            }
        }
    }

    return true;
}

[[nodiscard]] bool area_average_produces_diagonal_coverage() {
    PixelBuffer pixels(64, 64, PixelFormat::Rgb8);
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            const auto value = x == y ? 0 : 255;
            const auto row = pixels.row(y);
            row[x * 3] = std::byte { static_cast<unsigned char>(value) };
            row[x * 3 + 1] = std::byte { static_cast<unsigned char>(value) };
            row[x * 3 + 2] = std::byte { static_cast<unsigned char>(value) };
        }
    }

    TemporaryPngLogo logo("watermark_logo_test_diagonal.png");
    if (!logo.write(DecodedImage(std::move(pixels), ImageFormat::Png))) {
        return false;
    }

    const auto rendered = render_logo_over_white(
        logo.path(),
        NativeLogoIntrinsicSize { .width_px = 64.0, .height_px = 64.0 },
        PixelSize { .width = 16, .height = 16 });
    if (!rendered.has_value()) {
        return false;
    }

    auto has_line = false;
    auto has_intermediate = false;
    for (std::size_t y = 0; y < 16; ++y) {
        for (std::size_t x = 0; x < 16; ++x) {
            const auto rgb = rgb_at(rendered.value(), x, y);
            has_line = has_line || rgb[0] < 200;
            has_intermediate = has_intermediate || (rgb[0] >= 10 && rgb[0] <= 245);
        }
    }

    return has_line && has_intermediate;
}

[[nodiscard]] bool area_average_keeps_transparent_rgba_free_of_contamination() {
    PixelBuffer pixels(4, 8, PixelFormat::Rgba8);
    for (std::size_t y = 0; y < 4; ++y) {
        for (std::size_t x = 0; x < 4; ++x) {
            const auto row = pixels.row(y);
            row[x * 4] = std::byte { 255 };
            row[x * 4 + 1] = std::byte { 0 };
            row[x * 4 + 2] = std::byte { 0 };
            row[x * 4 + 3] = std::byte { 255 };
        }
    }
    for (std::size_t y = 4; y < 8; ++y) {
        for (std::size_t x = 0; x < 4; ++x) {
            const auto row = pixels.row(y);
            row[x * 4] = std::byte { 0 };
            row[x * 4 + 1] = std::byte { 255 };
            row[x * 4 + 2] = std::byte { 0 };
            row[x * 4 + 3] = std::byte { 0 };
        }
    }

    TemporaryPngLogo logo("watermark_logo_test_transparent.png");
    if (!logo.write(DecodedImage(std::move(pixels), ImageFormat::Png))) {
        return false;
    }

    const auto rendered = render_logo_over_white(
        logo.path(),
        NativeLogoIntrinsicSize { .width_px = 4.0, .height_px = 8.0 },
        PixelSize { .width = 4, .height = 1 });
    if (!rendered.has_value()) {
        return false;
    }

    for (std::size_t x = 0; x < 4; ++x) {
        const auto rgb = rgb_at(rendered.value(), x, 0);
        // White background blends into every channel equally, so G and B must
        // track each other. Contaminated straight-alpha filtering would leak
        // the green RGB of the transparent half, pushing G toward 255.
        if (rgb[0] < 245
            || rgb[1] <= 100
            || rgb[1] >= 220
            || std::abs(static_cast<int>(rgb[1]) - static_cast<int>(rgb[2])) > 30) {
            return false;
        }
    }

    return true;
}

[[nodiscard]] bool area_average_supports_16_bit_rgba() {
    PixelBuffer pixels(32, 32, PixelFormat::Rgb16);
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            const auto row = pixels.row(y);
            for (std::size_t channel = 0; channel < 3; ++channel) {
                const std::uint16_t sample = 32768;
                std::memcpy(row.data() + x * 6 + channel * 2, &sample, sizeof(sample));
            }
        }
    }

    TemporaryPngLogo logo("watermark_logo_test_16bit.png");
    if (!logo.write(DecodedImage(std::move(pixels), ImageFormat::Png))) {
        return false;
    }

    const auto rendered = render_logo_over_white(
        logo.path(),
        NativeLogoIntrinsicSize { .width_px = 32.0, .height_px = 32.0 },
        PixelSize { .width = 8, .height = 8 },
        PixelFormat::Rgb16);
    if (!rendered.has_value()) {
        return false;
    }

    for (std::size_t y = 0; y < 8; ++y) {
        for (std::size_t x = 0; x < 8; ++x) {
            for (std::size_t channel = 0; channel < 3; ++channel) {
                const auto sample = rgb16_channel_at(rendered.value(), x, y, channel);
                if (sample < 31744 || sample > 33792) {
                    return false;
                }
            }
        }
    }

    return true;
}

[[nodiscard]] bool lanczos_keeps_step_edge_transition_steep() {
    PixelBuffer pixels(64, 64, PixelFormat::Rgb8);
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            const auto value = x < 32 ? 0 : 255;
            const auto row = pixels.row(y);
            row[x * 3] = std::byte { static_cast<unsigned char>(value) };
            row[x * 3 + 1] = std::byte { static_cast<unsigned char>(value) };
            row[x * 3 + 2] = std::byte { static_cast<unsigned char>(value) };
        }
    }

    TemporaryPngLogo logo("watermark_logo_test_step.png");
    if (!logo.write(DecodedImage(std::move(pixels), ImageFormat::Png))) {
        return false;
    }

    const auto rendered = render_logo_over_white(
        logo.path(),
        NativeLogoIntrinsicSize { .width_px = 64.0, .height_px = 64.0 },
        PixelSize { .width = 16, .height = 16 });
    if (!rendered.has_value()) {
        return false;
    }

    // A sharp anti-aliased edge must transition from dark to bright within a
    // single output sample. The pre-fix bilinear path spreads the same edge
    // over multiple intermediate samples (about 127 at the boundary).
    for (std::size_t x = 0; x < 16; ++x) {
        const auto sample = rgb_at(rendered.value(), x, 8)[0];
        if (sample > 80 && sample < 190) {
            return false;
        }
    }

    return rgb_at(rendered.value(), 0, 8)[0] <= 5
        && rgb_at(rendered.value(), 15, 8)[0] >= 245;
}

}  // namespace

int main(int argument_count, char* arguments[]) {
    if (argument_count != 3) {
        return 1;
    }

    const auto png_path = std::filesystem::absolute(std::filesystem::u8path(arguments[1]));
    const auto svg_path = std::filesystem::absolute(std::filesystem::u8path(arguments[2]));
    if (!std::filesystem::is_regular_file(png_path) || !std::filesystem::is_regular_file(svg_path)) {
        return 2;
    }

    if (!renders_registered_png_logo(png_path)) {
        return 3;
    }

    if (!rasterizes_and_clips_svg_logo(svg_path)) {
        return 4;
    }

    if (!applies_an_srgb_tint_to_svg_logo(svg_path)) {
        return 5;
    }

    if (!area_average_preserves_constant_8_bit_color()) {
        return 6;
    }

    if (!area_average_approaches_checkerboard_mean()) {
        return 7;
    }

    if (!area_average_produces_diagonal_coverage()) {
        return 8;
    }

    if (!area_average_keeps_transparent_rgba_free_of_contamination()) {
        return 9;
    }

    if (!area_average_supports_16_bit_rgba()) {
        return 10;
    }

    if (!lanczos_keeps_step_edge_transition_steep()) {
        return 11;
    }

    return 0;
}
