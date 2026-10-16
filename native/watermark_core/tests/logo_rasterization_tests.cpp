#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <limits>
#include <optional>
#include <string>

#include "watermark_core/decoded_image.h"
#include "watermark_core/info_bar_logo_renderer.h"
#include "watermark_core/native_render_request.h"
#include "watermark_core/png_encoder.h"
#include "watermark_core/raster_frame_renderer.h"

namespace {

using watermark::core::DecodedImage;
using watermark::core::FrameSideType;
using watermark::core::ImageFormat;
using watermark::core::ImageErrorCode;
using watermark::core::InfoBarLogoRenderer;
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

[[nodiscard]] NativeLogoInfoBarItem make_boundary_logo(const std::filesystem::path& svg_path) {
    return NativeLogoInfoBarItem {
        .id = "boundary-logo",
        .bounds = NativeContentPixelRect { .x = 2, .y = 2, .width = 4, .height = 4 },
        .clip_bounds = NativeContentPixelRect { .x = 0, .y = 0, .width = 8, .height = 8 },
        .logo = NativeResolvedLogo {
            .asset_id = "fixture.svg",
            .resource_path = svg_path.string(),
            .format = NativeLogoFormat::Svg,
            .intrinsic_size = NativeLogoIntrinsicSize { .width_px = 120.0, .height_px = 40.0 },
        },
    };
}

[[nodiscard]] bool same_logo_pixels(const DecodedImage& left, const DecodedImage& right) {
    if (left.pixels().width() != right.pixels().width()
        || left.pixels().height() != right.pixels().height()
        || left.pixels().format() != right.pixels().format()) {
        return false;
    }
    for (std::size_t y = 0; y < left.pixels().height(); ++y) {
        const auto left_row = left.pixels().row(y);
        const auto right_row = right.pixels().row(y);
        if (!std::equal(left_row.begin(), left_row.end(), right_row.begin(), right_row.end())) {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool rejects_unrepresentable_logo_coordinates(const std::filesystem::path& svg_path) {
    struct Coordinate {
        bool is_clip;
        double NativeContentPixelRect::*member;
    };
    const std::array coordinates {
        Coordinate { false, &NativeContentPixelRect::x },
        Coordinate { false, &NativeContentPixelRect::y },
        Coordinate { false, &NativeContentPixelRect::width },
        Coordinate { false, &NativeContentPixelRect::height },
        Coordinate { true, &NativeContentPixelRect::x },
        Coordinate { true, &NativeContentPixelRect::y },
        Coordinate { true, &NativeContentPixelRect::width },
        Coordinate { true, &NativeContentPixelRect::height },
    };
    const std::array invalid_values {
        0x1p63,
        std::nextafter(0x1p63, std::numeric_limits<double>::infinity()),
        std::nextafter(-0x1p63, -std::numeric_limits<double>::infinity()),
        std::numeric_limits<double>::quiet_NaN(),
        std::numeric_limits<double>::infinity(),
        -std::numeric_limits<double>::infinity(),
    };
    const auto untouched = make_white_canvas(PixelSize { .width = 8, .height = 8 });
    for (const auto coordinate : coordinates) {
        for (const auto value : invalid_values) {
            auto logo = make_boundary_logo(svg_path);
            auto& rectangle = coordinate.is_clip ? logo.clip_bounds : logo.bounds;
            rectangle.*coordinate.member = value;
            // Clip origins begin at zero, so width/height inputs exercise
            // conversion of the end coordinate rather than the clip origin.
            auto destination = make_white_canvas(PixelSize { .width = 8, .height = 8 });
            const auto result = InfoBarLogoRenderer::render(destination, logo);
            const auto* expected_message = coordinate.is_clip
                ? "Logo clipping bounds cannot be converted to safe physical coordinates."
                : "Logo bounds cannot be converted to a positive physical rectangle.";
            if (result.succeeded() || result.error().code != ImageErrorCode::InvalidInput
                || result.error().message != expected_message
                || !same_logo_pixels(destination, untouched)) {
                return false;
            }
            if (!coordinate.is_clip) {
                const auto classification = InfoBarLogoRenderer::supports_auto_foreground(logo);
                if (classification.succeeded() || classification.error().code != ImageErrorCode::InvalidInput
                    || classification.error().message != expected_message) {
                    return false;
                }
            }
        }
    }
    return true;
}

[[nodiscard]] bool accepts_representable_logo_edges(const std::filesystem::path& svg_path) {
    const auto predecessor = std::nextafter(0x1p63, 0.0);
    const auto untouched = make_white_canvas(PixelSize { .width = 8, .height = 8 });
    for (const auto is_clip : { false, true }) {
        for (const auto member : { &NativeContentPixelRect::x, &NativeContentPixelRect::y }) {
            for (const auto value : { -0x1p63, predecessor }) {
                auto logo = make_boundary_logo(svg_path);
                auto& rectangle = is_clip ? logo.clip_bounds : logo.bounds;
                rectangle.*member = value;
                auto destination = make_white_canvas(PixelSize { .width = 8, .height = 8 });
                if (!InfoBarLogoRenderer::render(destination, logo).succeeded()
                    || !same_logo_pixels(destination, untouched)) {
                    return false;
                }
            }
        }
    }
    auto reference = make_white_canvas(PixelSize { .width = 8, .height = 8 });
    const auto reference_logo = make_boundary_logo(svg_path);
    if (!InfoBarLogoRenderer::render(reference, reference_logo).succeeded()
        || same_logo_pixels(reference, untouched)) {
        return false;
    }
    for (const auto member : { &NativeContentPixelRect::width, &NativeContentPixelRect::height }) {
        auto logo = reference_logo;
        logo.clip_bounds.*member = predecessor;
        auto destination = make_white_canvas(PixelSize { .width = 8, .height = 8 });
        if (!InfoBarLogoRenderer::render(destination, logo).succeeded()
            || !same_logo_pixels(destination, reference)) {
            return false;
        }
        // The conversion succeeds, then the existing raster-size cap rejects
        // the huge dimension before decoding or allocating a logo raster.
        logo = reference_logo;
        logo.bounds.*member = predecessor;
        const auto result = InfoBarLogoRenderer::render(destination, logo);
        if (result.succeeded() || result.error().code != ImageErrorCode::InvalidInput
            || result.error().message != "Logo bounds exceed supported raster dimensions."
            || !same_logo_pixels(destination, reference)) {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool preserves_logo_fractional_rounding(const std::filesystem::path& svg_path) {
    const auto matches_integer_rectangle = [&svg_path](
        NativeContentPixelRect bounds,
        NativeContentPixelRect clip,
        NativeContentPixelRect expected_bounds,
        NativeContentPixelRect expected_clip) {
        auto logo = make_boundary_logo(svg_path);
        logo.bounds = bounds;
        logo.clip_bounds = clip;
        auto actual = make_white_canvas(PixelSize { .width = 8, .height = 8 });
        if (!InfoBarLogoRenderer::render(actual, logo).succeeded()) {
            return false;
        }
        logo.bounds = expected_bounds;
        logo.clip_bounds = expected_clip;
        auto expected = make_white_canvas(PixelSize { .width = 8, .height = 8 });
        return InfoBarLogoRenderer::render(expected, logo).succeeded()
            && same_logo_pixels(actual, expected);
    };
    const auto base = make_boundary_logo(svg_path);
    for (const auto member : { &NativeContentPixelRect::x, &NativeContentPixelRect::y }) {
        for (const auto value : { 0.5, -0.5, 0.0, -0.0 }) {
            auto bounds = base.bounds;
            auto expected_bounds = base.bounds;
            bounds.*member = value;
            expected_bounds.*member = value == 0.5 ? 1 : value == -0.5 ? -1 : 0;
            if (!matches_integer_rectangle(bounds, base.clip_bounds, expected_bounds, base.clip_bounds)) {
                return false;
            }
        }
        for (const auto value : { 0.5, -0.5 }) {
            const auto size_member = member == &NativeContentPixelRect::x
                ? &NativeContentPixelRect::width : &NativeContentPixelRect::height;
            auto clip = base.clip_bounds;
            auto expected_clip = base.clip_bounds;
            clip.*member = value;
            clip.*size_member = 3;
            expected_clip.*member = value == 0.5 ? 1 : 0;
            expected_clip.*size_member = 2;
            if (!matches_integer_rectangle(base.bounds, clip, base.bounds, expected_clip)) {
                return false;
            }
        }
    }
    for (const auto member : { &NativeContentPixelRect::width, &NativeContentPixelRect::height }) {
        for (const auto value : { 3.5, 4.5 }) {
            auto bounds = base.bounds;
            auto expected_bounds = base.bounds;
            bounds.*member = value;
            expected_bounds.*member = value == 3.5 ? 4 : 5;
            if (!matches_integer_rectangle(bounds, base.clip_bounds, expected_bounds, base.clip_bounds)) {
                return false;
            }
            auto clip = base.clip_bounds;
            auto expected_clip = base.clip_bounds;
            clip.*member = value;
            expected_clip.*member = value == 3.5 ? 3 : 4;
            if (!matches_integer_rectangle(base.bounds, clip, base.bounds, expected_clip)) {
                return false;
            }
        }
    }
    return true;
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

[[nodiscard]] bool measures_16_bit_content_with_and_without_transparency() {
    for (const auto format : { PixelFormat::Rgb16, PixelFormat::Rgba16 }) {
        PixelBuffer pixels(8, 10, format);
        const auto info = pixels.format_info();
        for (std::size_t y = 0; y < pixels.height(); ++y) {
            for (std::size_t x = 0; x < pixels.width(); ++x) {
                const auto foreground = y >= 2 && y < 4 && x >= 2 && x < 6;
                for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                    const auto sample = static_cast<std::uint16_t>(channel == 3
                        ? (foreground ? 65535 : 0) : (foreground ? 1000 : 65000));
                    std::memcpy(pixels.row(y).data() + x * info.bytes_per_pixel + channel * 2,
                        &sample, sizeof(sample));
                }
            }
        }
        TemporaryPngLogo fixture(format == PixelFormat::Rgb16
            ? "watermark_logo_content_rgb16.png" : "watermark_logo_content_rgba16.png");
        if (!fixture.write(DecodedImage(std::move(pixels), ImageFormat::Png))) {
            return false;
        }
        const auto result = InfoBarLogoRenderer::measure_vertical_content_bounds(NativeResolvedLogo {
            .resource_path = fixture.path().string(),
            .format = NativeLogoFormat::Png,
            .intrinsic_size = { 8.0, 10.0 },
        });
        if (!result.succeeded() || std::abs(result.value().top - 0.2) > 0.000001
            || std::abs(result.value().bottom - 0.4) > 0.000001) {
            return false;
        }
    }
    return true;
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

    if (!rejects_unrepresentable_logo_coordinates(svg_path)) {
        return 12;
    }

    if (!accepts_representable_logo_edges(svg_path)) {
        return 13;
    }

    if (!preserves_logo_fractional_rounding(svg_path)) {
        return 14;
    }

    if (!measures_16_bit_content_with_and_without_transparency()) {
        return 15;
    }

    return 0;
}
