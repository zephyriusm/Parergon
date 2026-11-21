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
#include <string_view>
#include <utility>
#include <vector>

#include <lcms2.h>

#include "watermark_core/decoded_image.h"
#include "watermark_core/image_error.h"
#include "watermark_core/info_bar_text_renderer.h"
#include "watermark_core/native_render_request.h"
#include "watermark_core/pixel_buffer.h"

namespace {

using watermark::core::ColorProfile;
using watermark::core::DecodedImage;
using watermark::core::ImageErrorCode;
using watermark::core::ImageFormat;
using watermark::core::InfoBarTextRenderDiagnostics;
using watermark::core::InfoBarTextRenderer;
using watermark::core::NativeArgbColor;
using watermark::core::NativeContentPixelRect;
using watermark::core::NativeTextInfoBarItem;
using watermark::core::PixelBuffer;
using watermark::core::PixelFormat;
using watermark::core::TextMeasurement;
using watermark::core::TextRenderWarningCode;

constexpr std::string_view ChineseText        = "\xE4\xB8\xAD\xE6\x96\x87\xE6\xB5\x8B\xE8\xAF\x95";
constexpr std::string_view MultiplicationText = "XIAOMI \xC3\x97 LEICA";
constexpr std::string_view SymbolText         = "x \xC2\xB7 | / &";

struct ChangedBounds {
    bool        has_pixels       = false;
    std::size_t left             = 0;
    std::size_t top              = 0;
    std::size_t right_exclusive  = 0;
    std::size_t bottom_exclusive = 0;
};

[[nodiscard]] PixelBuffer make_solid_pixels(PixelFormat                  format,
                                            std::size_t                  width,
                                            std::size_t                  height,
                                            std::array<std::uint16_t, 4> color)
{
    PixelBuffer pixels(width, height, format);
    for (std::size_t y = 0; y < height; ++y) {
        auto row = pixels.row(y);
        for (std::size_t x = 0; x < width; ++x) {
            switch (format) {
                case PixelFormat::Rgb8: {
                    const auto offset = x * 3;
                    row[offset]       = std::byte{static_cast<unsigned char>(color[0])};
                    row[offset + 1]   = std::byte{static_cast<unsigned char>(color[1])};
                    row[offset + 2]   = std::byte{static_cast<unsigned char>(color[2])};
                    break;
                }

                case PixelFormat::Rgba8: {
                    const auto offset = x * 4;
                    row[offset]       = std::byte{static_cast<unsigned char>(color[0])};
                    row[offset + 1]   = std::byte{static_cast<unsigned char>(color[1])};
                    row[offset + 2]   = std::byte{static_cast<unsigned char>(color[2])};
                    row[offset + 3]   = std::byte{static_cast<unsigned char>(color[3])};
                    break;
                }

                case PixelFormat::Rgb16: {
                    const auto offset = x * 6;
                    std::memcpy(row.data() + offset, &color[0], sizeof(std::uint16_t));
                    std::memcpy(row.data() + offset + 2, &color[1], sizeof(std::uint16_t));
                    std::memcpy(row.data() + offset + 4, &color[2], sizeof(std::uint16_t));
                    break;
                }

                case PixelFormat::Rgba16: {
                    const auto offset = x * 8;
                    std::memcpy(row.data() + offset, &color[0], sizeof(std::uint16_t));
                    std::memcpy(row.data() + offset + 2, &color[1], sizeof(std::uint16_t));
                    std::memcpy(row.data() + offset + 4, &color[2], sizeof(std::uint16_t));
                    std::memcpy(row.data() + offset + 6, &color[3], sizeof(std::uint16_t));
                    break;
                }
            }
        }
    }

    return pixels;
}

[[nodiscard]] std::vector<std::byte> snapshot(const PixelBuffer &pixels)
{
    std::vector<std::byte> result;
    result.reserve(pixels.size_bytes());
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        const auto row = pixels.row(y);
        result.insert(result.end(), row.begin(), row.end());
    }
    return result;
}

[[nodiscard]] ChangedBounds changed_bounds(const PixelBuffer            &pixels,
                                           const std::vector<std::byte> &before)
{
    const auto bytes_per_pixel = static_cast<std::size_t>(pixels.format_info().bytes_per_pixel);
    if (bytes_per_pixel == 0 || before.size() != pixels.size_bytes()) {
        return {};
    }

    ChangedBounds result{
        .left             = pixels.width(),
        .top              = pixels.height(),
        .right_exclusive  = 0,
        .bottom_exclusive = 0,
    };
    std::size_t source_offset = 0;
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        const auto row = pixels.row(y);
        for (std::size_t x = 0; x < pixels.width(); ++x) {
            const auto pixel_offset = x * bytes_per_pixel;
            if (std::equal(
                    row.begin() + static_cast<std::ptrdiff_t>(pixel_offset),
                    row.begin() + static_cast<std::ptrdiff_t>(pixel_offset + bytes_per_pixel),
                    before.begin() + static_cast<std::ptrdiff_t>(source_offset + pixel_offset))) {
                continue;
            }

            result.has_pixels       = true;
            result.left             = std::min(result.left, x);
            result.top              = std::min(result.top, y);
            result.right_exclusive  = std::max(result.right_exclusive, x + 1);
            result.bottom_exclusive = std::max(result.bottom_exclusive, y + 1);
        }
        source_offset += row.size();
    }

    return result;
}

[[nodiscard]] NativeTextInfoBarItem make_text_item(
    std::string     id,
    std::string     text,
    std::string     font_path,
    double          font_size_px,
    NativeArgbColor color = NativeArgbColor{.alpha = 255, .red = 0, .green = 0, .blue = 0})
{
    return NativeTextInfoBarItem{
        .id = std::move(id),
        .bounds =
            NativeContentPixelRect{
                .x      = 0.0,
                .y      = 0.0,
                .width  = 1.0,
                .height = 1.0,
            },
        .clip_bounds =
            NativeContentPixelRect{
                .x      = 0.0,
                .y      = 0.0,
                .width  = 1.0,
                .height = 1.0,
            },
        .text         = std::move(text),
        .font_path    = std::move(font_path),
        .color        = color,
        .font_size_px = font_size_px,
    };
}

[[nodiscard]] bool approximately_equal(double left, double right)
{
    return std::abs(left - right) <= 0.000001;
}

[[nodiscard]] bool
measures_utf8_with_stable_harfbuzz_metrics(InfoBarTextRenderer &renderer,
                                           const std::string   &roboto_font_path,
                                           const std::string   &source_han_font_path)
{
    const std::array<std::pair<std::string_view, const std::string *>, 8> samples{
        std::pair{std::string_view("ILCE-7M4"), &roboto_font_path},
        std::pair{std::string_view("24-70mm F2.8 DG DN | Art 019"), &roboto_font_path},
        std::pair{std::string_view("70mm f/2.8 1/50s ISO 200"), &roboto_font_path},
        std::pair{std::string_view("2026-05-02 19:17"), &roboto_font_path},
        std::pair{std::string_view("SIGMA + SONY"), &roboto_font_path},
        std::pair{MultiplicationText, &roboto_font_path},
        std::pair{SymbolText, &roboto_font_path},
        std::pair{ChineseText, &source_han_font_path},
    };

    for (const auto &[text, font_path] : samples) {
        InfoBarTextRenderDiagnostics first_diagnostics;
        const auto                   first = renderer.measure(
            make_text_item("measure", std::string(text), *font_path, 24.0), first_diagnostics);
        InfoBarTextRenderDiagnostics second_diagnostics;
        const auto                   second = renderer.measure(
            make_text_item("measure", std::string(text), *font_path, 24.0), second_diagnostics);
        if (!first.succeeded() || !second.succeeded() || first.value().glyph_count == 0
            || !approximately_equal(first.value().advance_width_px, second.value().advance_width_px)
            || !approximately_equal(first.value().line_height_px, second.value().line_height_px)
            || first.value().glyph_count != second.value().glyph_count
            || !first_diagnostics.warnings.empty() || !second_diagnostics.warnings.empty()) {
            return false;
        }
    }

    InfoBarTextRenderDiagnostics small_diagnostics;
    const auto small = renderer.measure(make_text_item("small", "ILCE-7M4", roboto_font_path, 16.0),
                                        small_diagnostics);
    InfoBarTextRenderDiagnostics large_diagnostics;
    const auto large = renderer.measure(make_text_item("large", "ILCE-7M4", roboto_font_path, 32.0),
                                        large_diagnostics);
    if (!small.succeeded() || !large.succeeded()
        || large.value().advance_width_px <= small.value().advance_width_px
        || large.value().line_height_px <= small.value().line_height_px
        || approximately_equal(small.value().advance_width_px,
                               static_cast<double>(std::string_view("ILCE-7M4").size()) * 16.0)) {
        return false;
    }

    return true;
}

[[nodiscard]] bool
reports_missing_glyph_without_system_font_fallback(InfoBarTextRenderer &renderer,
                                                   const std::string   &roboto_font_path)
{
    InfoBarTextRenderDiagnostics diagnostics;
    const auto                   result = renderer.measure(
        make_text_item("missing-glyph", std::string(ChineseText), roboto_font_path, 24.0),
        diagnostics);
    return result.succeeded() && result.value().glyph_count > 0 && diagnostics.warnings.size() == 1
           && diagnostics.warnings.front().code == TextRenderWarningCode::MissingGlyph
           && diagnostics.warnings.front().item_id == "missing-glyph";
}

[[nodiscard]] bool rasterizes_utf8_chinese_text(InfoBarTextRenderer &renderer,
                                                const std::string   &source_han_font_path)
{
    auto         pixels = make_solid_pixels(PixelFormat::Rgb8, 220, 80, {255, 255, 255, 0});
    const auto   before = snapshot(pixels);
    DecodedImage image(std::move(pixels), ImageFormat::Png);
    auto item   = make_text_item("chinese", std::string(ChineseText), source_han_font_path, 28.0);
    item.bounds = NativeContentPixelRect{.x = 10.0, .y = 10.0, .width = 200.0, .height = 60.0};
    item.clip_bounds = item.bounds;
    InfoBarTextRenderDiagnostics diagnostics;
    const auto                   result = renderer.render(image, item, diagnostics);
    return result.succeeded() && diagnostics.warnings.empty()
           && changed_bounds(image.pixels(), before).has_pixels;
}

[[nodiscard]] bool rejects_invalid_final_font_size(InfoBarTextRenderer &renderer,
                                                   const std::string   &roboto_font_path)
{
    InfoBarTextRenderDiagnostics diagnostics;
    const auto                   result =
        renderer.measure(make_text_item("bad-size", "Text", roboto_font_path, 0.0), diagnostics);
    return !result.succeeded() && result.error().code == ImageErrorCode::InvalidFontSize;
}

[[nodiscard]] bool rejects_relative_font_paths(InfoBarTextRenderer &renderer)
{
    InfoBarTextRenderDiagnostics diagnostics;
    const auto                   result = renderer.measure(
        make_text_item("relative-path", "Text", "assets/fonts/Roboto-Regular.ttf", 16.0),
        diagnostics);
    return !result.succeeded() && result.error().code == ImageErrorCode::FontOpenFailed;
}

[[nodiscard]] bool clips_overflow_without_reflow_or_auto_shrink(InfoBarTextRenderer &renderer,
                                                                const std::string &roboto_font_path)
{
    auto         pixels = make_solid_pixels(PixelFormat::Rgb8, 220, 120, {255, 255, 255, 0});
    auto         before = snapshot(pixels);
    DecodedImage image(std::move(pixels), ImageFormat::Png);

    const auto oversized = make_text_item("oversized", "WWWWWWWWWWWW", roboto_font_path, 96.0);
    InfoBarTextRenderDiagnostics measurement_diagnostics;
    const auto                   measurement = renderer.measure(oversized, measurement_diagnostics);
    if (!measurement.succeeded() || measurement.value().advance_width_px <= 80.0
        || measurement.value().line_height_px <= 40.0) {
        return false;
    }

    auto final_item   = oversized;
    final_item.bounds = NativeContentPixelRect{.x = 20.0, .y = 10.0, .width = 80.0, .height = 40.0};
    final_item.clip_bounds = final_item.bounds;
    InfoBarTextRenderDiagnostics render_diagnostics;
    const auto                   render = renderer.render(image, final_item, render_diagnostics);
    const auto                   bounds = changed_bounds(image.pixels(), before);
    return render.succeeded() && bounds.has_pixels && bounds.left >= 20
           && bounds.right_exclusive <= 100 && bounds.top >= 10 && bounds.bottom_exclusive <= 50;
}

[[nodiscard]] bool rasterizes_managed_centered_final_bounds(InfoBarTextRenderer &renderer,
                                                            const std::string   &roboto_font_path)
{
    auto         pixels = make_solid_pixels(PixelFormat::Rgb8, 260, 140, {255, 255, 255, 0});
    auto         before = snapshot(pixels);
    DecodedImage image(std::move(pixels), ImageFormat::Png);
    auto         item = make_text_item("span",
                               "Metrics",
                               roboto_font_path,
                               24.0,
                               NativeArgbColor{.alpha = 255, .red = 0, .green = 0, .blue = 0});
    item.bounds = NativeContentPixelRect{.x = 20.0, .y = 58.0, .width = 220.0, .height = 24.0};
    item.clip_bounds =
        NativeContentPixelRect{.x = 20.0, .y = 20.0, .width = 220.0, .height = 100.0};
    InfoBarTextRenderDiagnostics diagnostics;
    const auto                   render = renderer.render(image, item, diagnostics);
    const auto                   bounds = changed_bounds(image.pixels(), before);
    const auto                   visual_center =
        (static_cast<double>(bounds.top) + static_cast<double>(bounds.bottom_exclusive)) / 2.0;
    return render.succeeded() && bounds.has_pixels && bounds.top >= 20
           && bounds.bottom_exclusive <= 120 && std::abs(visual_center - 70.0) <= 12.0;
}

[[nodiscard]] std::vector<std::byte> save_profile(cmsHPROFILE profile)
{
    cmsUInt32Number byte_count = 0;
    if (profile == nullptr || !cmsSaveProfileToMem(profile, nullptr, &byte_count)
        || byte_count == 0) {
        return {};
    }

    std::vector<unsigned char> raw(byte_count);
    if (!cmsSaveProfileToMem(profile, raw.data(), &byte_count)) {
        return {};
    }

    std::vector<std::byte> result;
    result.reserve(raw.size());
    for (const auto byte : raw) {
        result.push_back(std::byte{byte});
    }
    return result;
}

[[nodiscard]] std::vector<std::byte> create_rgb_profile(const cmsCIExyY       &white_point,
                                                        const cmsCIExyYTRIPLE &primaries,
                                                        double                 gamma,
                                                        bool use_srgb_transfer = false)
{
    cmsToneCurve *curve = nullptr;
    if (use_srgb_transfer) {
        const cmsFloat64Number parameters[5]{
            2.4,
            1.0 / 1.055,
            0.055 / 1.055,
            1.0 / 12.92,
            0.04045,
        };
        curve = cmsBuildParametricToneCurve(nullptr, 4, parameters);
    } else {
        curve = cmsBuildGamma(nullptr, gamma);
    }
    if (curve == nullptr) {
        return {};
    }

    cmsToneCurve *curves[3]{curve, curve, curve};
    const auto    profile = cmsCreateRGBProfile(&white_point, &primaries, curves);
    cmsFreeToneCurve(curve);
    const auto bytes = save_profile(profile);
    if (profile != nullptr) {
        cmsCloseProfile(profile);
    }
    return bytes;
}

[[nodiscard]] std::vector<std::byte> create_srgb_profile()
{
    const auto profile = cmsCreate_sRGBProfile();
    const auto bytes   = save_profile(profile);
    if (profile != nullptr) {
        cmsCloseProfile(profile);
    }
    return bytes;
}

[[nodiscard]] bool renders_colored_text(InfoBarTextRenderer          &renderer,
                                        PixelFormat                   format,
                                        NativeArgbColor               color,
                                        const std::vector<std::byte> &profile_data,
                                        const std::string            &roboto_font_path)
{
    const auto base          = color.red == 0 && color.green == 0 && color.blue == 0
                                   ? std::array<std::uint16_t, 4>{0xDD, 0xDD, 0xDD, 0xFF}
                                   : std::array<std::uint16_t, 4>{0x22, 0x22, 0x22, 0xFF};
    const auto expanded_base = std::array<std::uint16_t, 4>{
        static_cast<std::uint16_t>(base[0] * 257U),
        static_cast<std::uint16_t>(base[1] * 257U),
        static_cast<std::uint16_t>(base[2] * 257U),
        static_cast<std::uint16_t>(base[3] * 257U),
    };
    const auto background =
        (format == PixelFormat::Rgb16 || format == PixelFormat::Rgba16) ? expanded_base : base;
    auto         pixels = make_solid_pixels(format, 220, 80, background);
    const auto   before = snapshot(pixels);
    DecodedImage image(std::move(pixels), ImageFormat::Png, ColorProfile{.icc_data = profile_data});
    auto         item = make_text_item("color", "Color", roboto_font_path, 28.0, color);
    item.bounds      = NativeContentPixelRect{.x = 10.0, .y = 10.0, .width = 200.0, .height = 60.0};
    item.clip_bounds = item.bounds;
    InfoBarTextRenderDiagnostics diagnostics;
    const auto                   result = renderer.render(image, item, diagnostics);
    return result.succeeded() && image.pixels().format() == format
           && image.color_profile().has_value() && image.color_profile()->icc_data == profile_data
           && changed_bounds(image.pixels(), before).has_pixels;
}

[[nodiscard]] bool
color_manages_black_and_white_for_all_supported_pixel_formats(InfoBarTextRenderer &renderer,
                                                              const std::string   &roboto_font_path)
{
    const auto srgb = create_srgb_profile();
    const auto display_p3 =
        create_rgb_profile(cmsCIExyY{.x = 0.3127, .y = 0.3290, .Y = 1.0},
                           cmsCIExyYTRIPLE{
                               .Red   = cmsCIExyY{.x = 0.6800, .y = 0.3200, .Y = 1.0},
                               .Green = cmsCIExyY{.x = 0.2650, .y = 0.6900, .Y = 1.0},
                               .Blue  = cmsCIExyY{.x = 0.1500, .y = 0.0600, .Y = 1.0},
                           },
                           0.0,
                           true);
    const auto adobe_rgb =
        create_rgb_profile(cmsCIExyY{.x = 0.3127, .y = 0.3290, .Y = 1.0},
                           cmsCIExyYTRIPLE{
                               .Red   = cmsCIExyY{.x = 0.6400, .y = 0.3300, .Y = 1.0},
                               .Green = cmsCIExyY{.x = 0.2100, .y = 0.7100, .Y = 1.0},
                               .Blue  = cmsCIExyY{.x = 0.1500, .y = 0.0600, .Y = 1.0},
                           },
                           563.0 / 256.0);
    const auto prophoto_rgb =
        create_rgb_profile(cmsCIExyY{.x = 0.3457, .y = 0.3585, .Y = 1.0},
                           cmsCIExyYTRIPLE{
                               .Red   = cmsCIExyY{.x = 0.7347, .y = 0.2653, .Y = 1.0},
                               .Green = cmsCIExyY{.x = 0.1596, .y = 0.8404, .Y = 1.0},
                               .Blue  = cmsCIExyY{.x = 0.0366, .y = 0.0001, .Y = 1.0},
                           },
                           1.8);
    if (srgb.empty() || display_p3.empty() || adobe_rgb.empty() || prophoto_rgb.empty()) {
        return false;
    }

    const NativeArgbColor            black{.alpha = 255, .red = 0, .green = 0, .blue = 0};
    const NativeArgbColor            white{.alpha = 255, .red = 255, .green = 255, .blue = 255};
    const std::array<PixelFormat, 4> formats{
        PixelFormat::Rgb8,
        PixelFormat::Rgba8,
        PixelFormat::Rgb16,
        PixelFormat::Rgba16,
    };
    for (const auto format : formats) {
        if (!renders_colored_text(renderer, format, black, srgb, roboto_font_path)
            || !renders_colored_text(renderer, format, white, srgb, roboto_font_path)) {
            return false;
        }
    }

    for (const auto *profile : {&display_p3, &adobe_rgb, &prophoto_rgb}) {
        if (!renders_colored_text(renderer, PixelFormat::Rgba8, black, *profile, roboto_font_path)
            || !renders_colored_text(
                renderer, PixelFormat::Rgba8, white, *profile, roboto_font_path)) {
            return false;
        }
    }

    return true;
}

[[nodiscard]] bool synthetic_oblique_uses_measured_ink_and_does_not_change_cached_upright_glyphs(
    InfoBarTextRenderer &renderer, const std::string &font_path)
{
    auto item = make_text_item("oblique", std::string(ChineseText) + " HHHH", font_path, 48.0);
    item.font_face_index = 2 | (4 << 16);
    InfoBarTextRenderDiagnostics diagnostics;
    const auto                   upright = renderer.measure(item, diagnostics);
    item.synthetic_italic                = true;
    const auto oblique                   = renderer.measure(item, diagnostics);
    item.synthetic_italic                = false;
    const auto upright_again             = renderer.measure(item, diagnostics);
    if (!upright.succeeded() || !oblique.succeeded() || !upright_again.succeeded()
        || !approximately_equal(upright.value().advance_width_px, oblique.value().advance_width_px)
        || oblique.value().ink_right_px <= upright.value().ink_right_px
        || !approximately_equal(upright.value().ink_right_px, upright_again.value().ink_right_px)
        || !diagnostics.warnings.empty()) {
        return false;
    }

    item.bounds = {.x = 24.0, .y = 24.0, .width = 580.0, .height = oblique.value().line_height_px};
    item.clip_bounds = {.x = 0.0, .y = 0.0, .width = 640.0, .height = 180.0};
    std::vector<std::byte> upright_pixels;
    std::vector<std::byte> oblique_pixels;
    for (const auto italic : {false, true, false}) {
        auto         pixels = make_solid_pixels(PixelFormat::Rgb8, 640, 180, {255, 255, 255, 0});
        const auto   before = snapshot(pixels);
        DecodedImage image(std::move(pixels), ImageFormat::Png);
        item.synthetic_italic = italic;
        if (!renderer.render(image, item, diagnostics).succeeded()) {
            return false;
        }
        const auto rendered = snapshot(image.pixels());
        if (italic) {
            const auto painted        = changed_bounds(image.pixels(), before);
            const auto measured_right = item.bounds.x + oblique.value().ink_right_px;
            if (!painted.has_pixels
                || std::abs(static_cast<double>(painted.right_exclusive) - measured_right) > 2.0) {
                return false;
            }
            oblique_pixels = rendered;
        } else if (upright_pixels.empty()) {
            upright_pixels = rendered;
        } else if (upright_pixels != rendered) {
            return false;
        }
    }
    return upright_pixels != oblique_pixels;
}

[[nodiscard]] bool
synthetic_bold_matches_ink_and_preserves_cached_regular_runs(InfoBarTextRenderer &renderer,
                                                             const std::string   &font_path)
{
    auto item = make_text_item("synthetic-bold", "Watermark 012345", font_path, 48.0);
    InfoBarTextRenderDiagnostics diagnostics;
    const auto                   regular_metrics = renderer.measure(item, diagnostics);
    if (!regular_metrics.succeeded()) {
        return false;
    }
    constexpr std::array<std::pair<bool, bool>, 5> styles{{
        {false, false},
        {true, false},
        {true, true},
        {false, true},
        {false, false},
    }};
    std::array<std::vector<std::byte>, 4>          rendered_styles;
    std::array<double, 4>                          coverage{};
    for (std::size_t index = 0; index < styles.size(); ++index) {
        item.synthetic_bold   = styles[index].first;
        item.synthetic_italic = styles[index].second;
        const auto measured   = renderer.measure(item, diagnostics);
        if (!measured.succeeded() || !diagnostics.warnings.empty()
            || !approximately_equal(measured.value().advance_width_px,
                                    regular_metrics.value().advance_width_px)
            || !approximately_equal(measured.value().line_height_px,
                                    regular_metrics.value().line_height_px)
            || measured.value().glyph_count != regular_metrics.value().glyph_count) {
            return false;
        }
        const auto &metrics = measured.value();
        item.bounds         = {.x      = 24.0,
                               .y      = 24.0,
                               .width  = metrics.advance_width_px,
                               .height = metrics.line_height_px};
        item.clip_bounds    = {.x = 0.0, .y = 0.0, .width = 640.0, .height = 180.0};
        auto         pixels = make_solid_pixels(PixelFormat::Rgb8, 640, 180, {255, 255, 255, 0});
        const auto   before = snapshot(pixels);
        DecodedImage image(std::move(pixels), ImageFormat::Png);
        if (!renderer.render(image, item, diagnostics).succeeded()) {
            return false;
        }
        const auto painted  = changed_bounds(image.pixels(), before);
        const auto baseline = item.bounds.y + metrics.ascender_px;
        if (!painted.has_pixels
            || std::abs(static_cast<double>(painted.left) - (item.bounds.x + metrics.ink_left_px))
                   > 2.0
            || std::abs(static_cast<double>(painted.right_exclusive)
                        - (item.bounds.x + metrics.ink_right_px))
                   > 2.0
            || std::abs(static_cast<double>(painted.top) - (baseline + metrics.ink_top_px)) > 2.0
            || std::abs(static_cast<double>(painted.bottom_exclusive)
                        - (baseline + metrics.ink_bottom_px))
                   > 2.0) {
            return false;
        }
        const auto rendered = snapshot(image.pixels());
        if (index == styles.size() - 1) {
            if (rendered != rendered_styles[0]
                || !approximately_equal(metrics.ink_left_px, regular_metrics.value().ink_left_px)
                || !approximately_equal(metrics.ink_top_px, regular_metrics.value().ink_top_px)
                || !approximately_equal(metrics.ink_right_px, regular_metrics.value().ink_right_px)
                || !approximately_equal(metrics.ink_bottom_px,
                                        regular_metrics.value().ink_bottom_px)) {
                return false;
            }
            continue;
        }
        rendered_styles[index] = rendered;
        for (std::size_t y = 0; y < image.pixels().height(); ++y) {
            const auto row = image.pixels().row(y);
            for (std::size_t x = 0; x < image.pixels().width(); ++x) {
                coverage[index] += 255.0 - std::to_integer<unsigned char>(row[x * 3]);
            }
        }
    }
    return rendered_styles[1] != rendered_styles[0] && rendered_styles[2] != rendered_styles[1]
           && rendered_styles[2] != rendered_styles[3] && coverage[1] > coverage[0]
           && coverage[2] > coverage[3];
}

[[nodiscard]] bool checks_glyph_coordinate_limits_before_conversion(InfoBarTextRenderer &renderer,
                                                                    const std::string   &font_path)
{
    struct CoordinateCase {
        double         value;
        bool           accepted;
        ImageErrorCode error_code;
    };
    constexpr auto   infinity = std::numeric_limits<double>::infinity();
    const std::array cases{
        CoordinateCase{0x1p63, false, ImageErrorCode::RasterizationFailed},
        CoordinateCase{
            std::nextafter(0x1p63, infinity), false, ImageErrorCode::RasterizationFailed},
        CoordinateCase{std::nextafter(0x1p63, 0.0), true, ImageErrorCode::None},
        CoordinateCase{-0x1p63, true, ImageErrorCode::None},
        CoordinateCase{std::nextafter(-0x1p63, 0.0), true, ImageErrorCode::None},
        CoordinateCase{
            std::nextafter(-0x1p63, -infinity), false, ImageErrorCode::RasterizationFailed},
        CoordinateCase{infinity, false, ImageErrorCode::InvalidInput},
        CoordinateCase{-infinity, false, ImageErrorCode::InvalidInput},
        CoordinateCase{
            std::numeric_limits<double>::quiet_NaN(), false, ImageErrorCode::InvalidInput},
    };
    for (const auto horizontal : {true, false}) {
        for (const auto &test : cases) {
            auto item        = make_text_item("coordinate-limit", "M", font_path, 24.0);
            item.bounds      = {.x = 8.0, .y = 8.0, .width = 32.0, .height = 32.0};
            item.clip_bounds = {.x = 0.0, .y = 0.0, .width = 64.0, .height = 64.0};
            (horizontal ? item.bounds.x : item.bounds.y) = test.value;
            DecodedImage image(make_solid_pixels(PixelFormat::Rgb8, 64, 64, {255, 255, 255, 0}),
                               ImageFormat::Png);
            const auto   before = snapshot(image.pixels());
            InfoBarTextRenderDiagnostics diagnostics;
            const auto                   result = renderer.render(image, item, diagnostics);
            if (result.succeeded() != test.accepted || snapshot(image.pixels()) != before
                || !diagnostics.warnings.empty()) {
                return false;
            }
            if (!test.accepted
                && (result.error().code != test.error_code
                    || result.error().message
                           != (test.error_code == ImageErrorCode::InvalidInput
                                   ? "Resolved text bounds and clip bounds must be finite with "
                                     "positive dimensions."
                                   : "The glyph bitmap bounds cannot be represented safely."))) {
                return false;
            }
        }
    }
    return true;
}

[[nodiscard]] bool clamps_large_text_clips_to_the_canvas(InfoBarTextRenderer &renderer,
                                                         const std::string   &font_path)
{
    for (const auto horizontal : {true, false}) {
        for (const auto outside : {true, false}) {
            auto item        = make_text_item("large-clip", "M", font_path, 24.0);
            item.bounds      = {.x = 8.0, .y = 8.0, .width = 32.0, .height = 32.0};
            item.clip_bounds = {.x = 0.0, .y = 0.0, .width = 64.0, .height = 64.0};
            if (outside) {
                (horizontal ? item.clip_bounds.x : item.clip_bounds.y) = 0x1p63;
            } else {
                (horizontal ? item.clip_bounds.width : item.clip_bounds.height) = 0x1p63;
            }
            DecodedImage image(make_solid_pixels(PixelFormat::Rgb8, 64, 64, {255, 255, 255, 0}),
                               ImageFormat::Png);
            const auto   before = snapshot(image.pixels());
            InfoBarTextRenderDiagnostics diagnostics;
            const auto                   result = renderer.render(image, item, diagnostics);
            if (!result.succeeded() || !diagnostics.warnings.empty()
                || changed_bounds(image.pixels(), before).has_pixels == outside) {
                return false;
            }
        }
    }
    return true;
}

} // namespace

int main(int argument_count, char *arguments[])
{
    if (argument_count != 4) {
        return 1;
    }

    const std::string roboto_font_path(arguments[1]);
    const std::string source_han_font_path(arguments[2]);
    const std::string script_font_path(arguments[3]);
    if (!std::filesystem::exists(std::filesystem::u8path(roboto_font_path))
        || !std::filesystem::exists(std::filesystem::u8path(source_han_font_path))
        || !std::filesystem::exists(std::filesystem::u8path(script_font_path))) {
        return 2;
    }

    auto renderer_result = InfoBarTextRenderer::create();
    if (!renderer_result.succeeded()) {
        return 3;
    }
    auto renderer = std::move(renderer_result).take_value();

    if (!checks_glyph_coordinate_limits_before_conversion(renderer, roboto_font_path)
        || !clamps_large_text_clips_to_the_canvas(renderer, roboto_font_path)) {
        return 15;
    }

    if (!synthetic_oblique_uses_measured_ink_and_does_not_change_cached_upright_glyphs(
            renderer, source_han_font_path)) {
        return 13;
    }
    if (!synthetic_bold_matches_ink_and_preserves_cached_regular_runs(renderer, roboto_font_path)
        || !synthetic_bold_matches_ink_and_preserves_cached_regular_runs(renderer,
                                                                         script_font_path)) {
        return 14;
    }

    auto regular            = make_text_item("regular", "Watermark 012345", roboto_font_path, 24.0);
    regular.font_face_index = 4 << 16;
    auto bold               = regular;
    bold.font_face_index    = 7 << 16;
    InfoBarTextRenderDiagnostics instance_diagnostics;
    const auto                   regular_metrics = renderer.measure(regular, instance_diagnostics);
    const auto                   bold_metrics    = renderer.measure(bold, instance_diagnostics);
    const auto                   regular_again   = renderer.measure(regular, instance_diagnostics);
    if (!regular_metrics.succeeded() || !bold_metrics.succeeded() || !regular_again.succeeded()
        || approximately_equal(regular_metrics.value().advance_width_px,
                               bold_metrics.value().advance_width_px)
        || !approximately_equal(regular_metrics.value().advance_width_px,
                                regular_again.value().advance_width_px)) {
        return 12;
    }

    if (!measures_utf8_with_stable_harfbuzz_metrics(
            renderer, roboto_font_path, source_han_font_path)) {
        return 4;
    }

    if (!reports_missing_glyph_without_system_font_fallback(renderer, roboto_font_path)) {
        return 5;
    }

    if (!rasterizes_utf8_chinese_text(renderer, source_han_font_path)) {
        return 6;
    }

    if (!rejects_invalid_final_font_size(renderer, roboto_font_path)) {
        return 7;
    }

    if (!rejects_relative_font_paths(renderer)) {
        return 8;
    }

    if (!clips_overflow_without_reflow_or_auto_shrink(renderer, roboto_font_path)) {
        return 9;
    }

    if (!rasterizes_managed_centered_final_bounds(renderer, roboto_font_path)) {
        return 10;
    }

    if (!color_manages_black_and_white_for_all_supported_pixel_formats(renderer,
                                                                       roboto_font_path)) {
        return 11;
    }

    return 0;
}
