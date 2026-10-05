#include "watermark_core/text_measurement_api.h"

#include <exception>
#include <string>
#include <utility>

#include "watermark_core/info_bar_text_renderer.h"
#include "watermark_core/native_render_request.h"

namespace {

[[nodiscard]] watermark::core::NativeTextMeasurementStatus to_status(
    const watermark::core::ImageResult<watermark::core::TextMeasurement>& result,
    watermark::core::NativeTextMeasurement* output) {
    if (!result.succeeded()) {
        return watermark::core::NativeTextMeasurementStatus::MeasurementFailed;
    }

    const auto& measurement = result.value();
    *output = watermark::core::NativeTextMeasurement {
        .advance_width_px = measurement.advance_width_px,
        .ascender_px = measurement.ascender_px,
        .descender_px = measurement.descender_px,
        .line_height_px = measurement.line_height_px,
        .glyph_count = measurement.glyph_count,
        .has_ink = measurement.has_ink ? 1 : 0,
        .ink_left_px = measurement.ink_left_px,
        .ink_top_px = measurement.ink_top_px,
        .ink_right_px = measurement.ink_right_px,
        .ink_bottom_px = measurement.ink_bottom_px,
    };
    return watermark::core::NativeTextMeasurementStatus::Success;
}

}  // namespace

extern "C" std::int32_t watermark_measure_text_utf8(
    const char* font_path_utf8,
    const char* text_utf8,
    double font_size_px,
    watermark::core::NativeTextMeasurement* output) noexcept {
    return watermark_measure_text_face_utf8(font_path_utf8, 0, text_utf8, font_size_px, output);
}

extern "C" std::int32_t watermark_measure_text_face_utf8(
    const char* font_path_utf8,
    std::int32_t font_face_index,
    const char* text_utf8,
    double font_size_px,
    watermark::core::NativeTextMeasurement* output) noexcept {
    return watermark_measure_text_styled_utf8(font_path_utf8, font_face_index, 0, text_utf8, font_size_px, output);
}

extern "C" std::int32_t watermark_measure_text_styled_utf8(
    const char* font_path_utf8,
    std::int32_t font_face_index,
    std::int32_t synthetic_italic,
    const char* text_utf8,
    double font_size_px,
    watermark::core::NativeTextMeasurement* output) noexcept {
    return watermark_measure_text_styled_v3_utf8(font_path_utf8, font_face_index, synthetic_italic,
        0, text_utf8, font_size_px, output);
}

extern "C" std::int32_t watermark_measure_text_styled_v3_utf8(
    const char* font_path_utf8,
    std::int32_t font_face_index,
    std::int32_t synthetic_italic,
    std::int32_t synthetic_bold,
    const char* text_utf8,
    double font_size_px,
    watermark::core::NativeTextMeasurement* output) noexcept {
    if (font_path_utf8 == nullptr || text_utf8 == nullptr || output == nullptr || font_face_index < 0
        || (synthetic_italic != 0 && synthetic_italic != 1)
        || (synthetic_bold != 0 && synthetic_bold != 1)) {
        return static_cast<std::int32_t>(watermark::core::NativeTextMeasurementStatus::InvalidArgument);
    }

    try {
        auto renderer = watermark::core::InfoBarTextRenderer::create();
        if (!renderer.succeeded()) {
            return static_cast<std::int32_t>(watermark::core::NativeTextMeasurementStatus::MeasurementFailed);
        }

        watermark::core::InfoBarTextRenderDiagnostics diagnostics;
        const auto result = renderer.value().measure(
            watermark::core::NativeTextInfoBarItem {
                .id = "measurement",
                .bounds = {
                    .x = 0.0,
                    .y = 0.0,
                    .width = 1.0,
                    .height = 1.0,
                },
                .clip_bounds = {
                    .x = 0.0,
                    .y = 0.0,
                    .width = 1.0,
                    .height = 1.0,
                },
                .text = std::string(text_utf8),
                .font_path = std::string(font_path_utf8),
                .color = {
                    .alpha = 255,
                    .red = 0,
                    .green = 0,
                    .blue = 0,
                },
                .font_size_px = font_size_px,
                .font_face_index = font_face_index,
                .synthetic_italic = synthetic_italic != 0,
                .synthetic_bold = synthetic_bold != 0,
            },
            diagnostics);
        return static_cast<std::int32_t>(to_status(result, output));
    } catch (const std::exception&) {
        return static_cast<std::int32_t>(watermark::core::NativeTextMeasurementStatus::MeasurementFailed);
    } catch (...) {
        return static_cast<std::int32_t>(watermark::core::NativeTextMeasurementStatus::MeasurementFailed);
    }
}
