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
    double        advance_width_px = 0.0;
    double        ascender_px      = 0.0;
    double        descender_px     = 0.0;
    double        line_height_px   = 0.0;
    std::uint32_t glyph_count      = 0;
    std::int32_t  has_ink          = 0;
    double        ink_left_px      = 0.0;
    double        ink_top_px       = 0.0;
    double        ink_right_px     = 0.0;
    double        ink_bottom_px    = 0.0;
};

enum class NativeTextMeasurementStatus : std::int32_t {
    Success           = 0,
    InvalidArgument   = 1,
    MeasurementFailed = 2,
};

} // namespace watermark::core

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
WATERMARK_TEXT_MEASUREMENT_EXPORT std::int32_t
                                  watermark_measure_text_utf8(const char                             *font_path_utf8,
                                                              const char                             *text_utf8,
                                                              double                                  font_size_px,
                                                              watermark::core::NativeTextMeasurement *output) noexcept;

/// Measures a collection member / variable-font named instance using the
/// FreeType face index (member in bits 0..15, instance in bits 16..30).
WATERMARK_TEXT_MEASUREMENT_EXPORT std::int32_t
                                  watermark_measure_text_face_utf8(const char                             *font_path_utf8,
                                                                   std::int32_t                            font_face_index,
                                                                   const char                             *text_utf8,
                                                                   double                                  font_size_px,
                                                                   watermark::core::NativeTextMeasurement *output) noexcept;

/// Adds a synthetic oblique before rasterization, shared with final rendering.
/// synthetic_italic must be 0 (upright/native italic) or 1 (synthetic oblique).
WATERMARK_TEXT_MEASUREMENT_EXPORT std::int32_t
                                  watermark_measure_text_styled_utf8(const char                             *font_path_utf8,
                                                                     std::int32_t                            font_face_index,
                                                                     std::int32_t                            synthetic_italic,
                                                                     const char                             *text_utf8,
                                                                     double                                  font_size_px,
                                                                     watermark::core::NativeTextMeasurement *output) noexcept;

/// Adds independent synthetic oblique and light outline emboldening. Both
/// flags must be 0 or 1. Older entry points retain their ABI and disable bold.
WATERMARK_TEXT_MEASUREMENT_EXPORT std::int32_t
                                  watermark_measure_text_styled_v3_utf8(const char                             *font_path_utf8,
                                                                        std::int32_t                            font_face_index,
                                                                        std::int32_t                            synthetic_italic,
                                                                        std::int32_t                            synthetic_bold,
                                                                        const char                             *text_utf8,
                                                                        double                                  font_size_px,
                                                                        watermark::core::NativeTextMeasurement *output) noexcept;

/// Measures a resolved text-item JSON object, including explicit fallback queues.
/// Error text is UTF-8, null-terminated, and truncated to the supplied capacity.
/// Pass a null error buffer with zero capacity when diagnostics are not required.
WATERMARK_TEXT_MEASUREMENT_EXPORT std::int32_t
watermark_measure_text_fallback_v4_utf8(const char                             *text_item_json_utf8,
                                        watermark::core::NativeTextMeasurement *output,
                                        char                                   *error_message,
                                        std::uint64_t error_message_capacity) noexcept;

/// Adds successful per-face fallback diagnostics as a complete UTF-8 JSON
/// object: {"fallbacks":[{"text":"...","fontPath":"...","fontFaceIndex":0}]}.
/// The diagnostics buffer must include room for a terminating null byte.
/// An insufficient buffer returns MeasurementFailed and an empty diagnostics
/// buffer, with the required capacity included in the error message.
WATERMARK_TEXT_MEASUREMENT_EXPORT std::int32_t
watermark_measure_text_fallback_v5_utf8(const char                             *text_item_json_utf8,
                                        watermark::core::NativeTextMeasurement *output,
                                        char         *diagnostics_json_utf8,
                                        std::uint64_t diagnostics_capacity,
                                        char         *error_message,
                                        std::uint64_t error_message_capacity) noexcept;

/// Borrowed UTF-8 log sink callback; pointers remain valid only for the synchronous call.
using WatermarkTextLogSinkCallback = void (*)(std::uint32_t level,
                                              const char   *category_utf8,
                                              std::uint32_t category_size,
                                              const char   *message_utf8,
                                              std::uint32_t message_size,
                                              std::uint32_t native_thread_id);

WATERMARK_TEXT_MEASUREMENT_EXPORT void
watermark_set_text_log_sink(WatermarkTextLogSinkCallback callback) noexcept;

WATERMARK_TEXT_MEASUREMENT_EXPORT void
watermark_set_text_minimum_log_level(std::uint32_t minimum_level) noexcept;

WATERMARK_TEXT_MEASUREMENT_EXPORT std::uint32_t
watermark_get_last_text_error_utf8(char *buffer, std::uint32_t capacity) noexcept;
}
