#pragma once

#include <cstddef>
#include <cstdint>

namespace watermark::core {

/// <summary>
/// Final-pixel metrics returned by the native FreeType + HarfBuzz measurement
/// API. The API deliberately exposes measurements only: it has no knowledge
/// of InfoBar Grid placement, templates, or rendering targets.
/// </summary>
struct NativeTextMeasurement {
    double advance_width_px = 0.0;
    double ascender_px = 0.0;
    double descender_px = 0.0;
    double line_height_px = 0.0;
    std::uint32_t glyph_count = 0;
    std::int32_t has_ink = 0;
    double ink_left_px = 0.0;
    double ink_top_px = 0.0;
    double ink_right_px = 0.0;
    double ink_bottom_px = 0.0;
};

enum class NativeTextMeasurementStatus : std::int32_t {
    Success = 0,
    InvalidArgument = 1,
    MeasurementFailed = 2,
};

}  // namespace watermark::core

#if defined(_WIN32) && defined(WATERMARK_TEXT_MEASUREMENT_BUILD)
#define WATERMARK_TEXT_MEASUREMENT_EXPORT __declspec(dllexport)
#elif defined(_WIN32)
#define WATERMARK_TEXT_MEASUREMENT_EXPORT __declspec(dllimport)
#else
#define WATERMARK_TEXT_MEASUREMENT_EXPORT __attribute__((visibility("default")))
#endif

extern "C" {

/// <summary>
/// Measures one UTF-8 text run at a final pixel font size through the same
/// FreeType + HarfBuzz implementation used by Native rasterization. It never
/// computes item placement, bounds, clipping, or any other layout decision.
/// </summary>
WATERMARK_TEXT_MEASUREMENT_EXPORT std::int32_t watermark_measure_text_utf8(
    const char* font_path_utf8,
    const char* text_utf8,
    double font_size_px,
    watermark::core::NativeTextMeasurement* output) noexcept;

}
