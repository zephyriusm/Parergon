#include "watermark_core/text_measurement_api.h"

#include <algorithm>
#include <cstring>
#include <exception>
#include <limits>
#include <string>
#include <utility>

#include <nlohmann/json.hpp>

#include "watermark_core/diagnostics.h"
#include "watermark_core/info_bar_text_renderer.h"
#include "watermark_core/native_render_request.h"

namespace {

namespace diag = watermark::core::diag;

void copy_error(std::string_view message, char *output, std::uint64_t capacity) noexcept
{
    if (output == nullptr || capacity == 0) {
        return;
    }
    const auto length = std::min<std::uint64_t>(message.size(), capacity - 1);
    if (length != 0) {
        std::memcpy(output, message.data(), static_cast<std::size_t>(length));
    }
    output[length] = '\0';
}

void record_text_error(std::string_view message,
                       char            *output   = nullptr,
                       std::uint64_t    capacity = 0) noexcept
{
    diag::report_error("Native.Text", message);
    copy_error(message, output, capacity);
}

[[nodiscard]] watermark::core::NativeTextMeasurementStatus
to_status(const watermark::core::ImageResult<watermark::core::TextMeasurement> &result,
          watermark::core::NativeTextMeasurement                               *output)
{
    if (!result.succeeded()) {
        return watermark::core::NativeTextMeasurementStatus::MeasurementFailed;
    }

    const auto &measurement = result.value();
    *output                 = watermark::core::NativeTextMeasurement{
                        .advance_width_px = measurement.advance_width_px,
                        .ascender_px      = measurement.ascender_px,
                        .descender_px     = measurement.descender_px,
                        .line_height_px   = measurement.line_height_px,
                        .glyph_count      = measurement.glyph_count,
                        .has_ink          = measurement.has_ink ? 1 : 0,
                        .ink_left_px      = measurement.ink_left_px,
                        .ink_top_px       = measurement.ink_top_px,
                        .ink_right_px     = measurement.ink_right_px,
                        .ink_bottom_px    = measurement.ink_bottom_px,
    };
    return watermark::core::NativeTextMeasurementStatus::Success;
}

} // namespace

extern "C" std::int32_t
watermark_measure_text_utf8(const char                             *font_path_utf8,
                            const char                             *text_utf8,
                            double                                  font_size_px,
                            watermark::core::NativeTextMeasurement *output) noexcept
{
    return watermark_measure_text_face_utf8(font_path_utf8, 0, text_utf8, font_size_px, output);
}

extern "C" std::int32_t
watermark_measure_text_face_utf8(const char                             *font_path_utf8,
                                 std::int32_t                            font_face_index,
                                 const char                             *text_utf8,
                                 double                                  font_size_px,
                                 watermark::core::NativeTextMeasurement *output) noexcept
{
    return watermark_measure_text_styled_utf8(
        font_path_utf8, font_face_index, 0, text_utf8, font_size_px, output);
}

extern "C" std::int32_t
watermark_measure_text_styled_utf8(const char                             *font_path_utf8,
                                   std::int32_t                            font_face_index,
                                   std::int32_t                            synthetic_italic,
                                   const char                             *text_utf8,
                                   double                                  font_size_px,
                                   watermark::core::NativeTextMeasurement *output) noexcept
{
    return watermark_measure_text_styled_v3_utf8(
        font_path_utf8, font_face_index, synthetic_italic, 0, text_utf8, font_size_px, output);
}

extern "C" std::int32_t
watermark_measure_text_styled_v3_utf8(const char                             *font_path_utf8,
                                      std::int32_t                            font_face_index,
                                      std::int32_t                            synthetic_italic,
                                      std::int32_t                            synthetic_bold,
                                      const char                             *text_utf8,
                                      double                                  font_size_px,
                                      watermark::core::NativeTextMeasurement *output) noexcept
{
    diag::clear_last_error();
    if (font_path_utf8 == nullptr || text_utf8 == nullptr || output == nullptr
        || font_face_index < 0 || (synthetic_italic != 0 && synthetic_italic != 1)
        || (synthetic_bold != 0 && synthetic_bold != 1)) {
        record_text_error("Invalid text measurement arguments.");
        return static_cast<std::int32_t>(
            watermark::core::NativeTextMeasurementStatus::InvalidArgument);
    }

    try {
        auto renderer = watermark::core::InfoBarTextRenderer::create();
        if (!renderer.succeeded()) {
            record_text_error(renderer.error().message);
            return static_cast<std::int32_t>(
                watermark::core::NativeTextMeasurementStatus::MeasurementFailed);
        }

        watermark::core::InfoBarTextRenderDiagnostics diagnostics;
        const auto                                    result = renderer.value().measure(
            watermark::core::NativeTextInfoBarItem{
                                                   .id = "measurement",
                                                   .bounds =
                                                       {
                                                           .x      = 0.0,
                                                           .y      = 0.0,
                                                           .width  = 1.0,
                                                           .height = 1.0,
                    },
                                                   .clip_bounds =
                                                       {
                                                           .x      = 0.0,
                                                           .y      = 0.0,
                                                           .width  = 1.0,
                                                           .height = 1.0,
                    },
                                                   .text      = std::string(text_utf8),
                                                   .font_path = std::string(font_path_utf8),
                                                   .color =
                                                       {
                                                           .alpha = 255,
                                                           .red   = 0,
                                                           .green = 0,
                                                           .blue  = 0,
                    },
                                                   .font_size_px     = font_size_px,
                                                   .font_face_index  = font_face_index,
                                                   .synthetic_italic = synthetic_italic != 0,
                                                   .synthetic_bold   = synthetic_bold != 0,
            },
            diagnostics);
        if (!result.succeeded()) {
            record_text_error(result.error().message);
        }
        return static_cast<std::int32_t>(to_status(result, output));
    } catch (const std::exception &exception) {
        record_text_error(exception.what());
        return static_cast<std::int32_t>(
            watermark::core::NativeTextMeasurementStatus::MeasurementFailed);
    } catch (...) {
        record_text_error("Text measurement failed.");
        return static_cast<std::int32_t>(
            watermark::core::NativeTextMeasurementStatus::MeasurementFailed);
    }
}

extern "C" std::int32_t
watermark_measure_text_fallback_v4_utf8(const char                             *text_item_json_utf8,
                                        watermark::core::NativeTextMeasurement *output,
                                        char                                   *error_message,
                                        std::uint64_t error_message_capacity) noexcept
{
    using watermark::core::NativeTextMeasurementStatus;
    diag::clear_last_error();
    copy_error({}, error_message, error_message_capacity);
    if (text_item_json_utf8 == nullptr || output == nullptr
        || (error_message == nullptr && error_message_capacity != 0)
        || error_message_capacity > std::numeric_limits<std::size_t>::max()) {
        record_text_error("Invalid text measurement arguments.",
                          error_message,
                          error_message_capacity > std::numeric_limits<std::size_t>::max()
                              ? 0
                              : error_message_capacity);
        return static_cast<std::int32_t>(NativeTextMeasurementStatus::InvalidArgument);
    }
    *output = {};
    try {
        auto parsed = watermark::core::parse_native_text_measurement_item(text_item_json_utf8);
        if (!parsed.succeeded()) {
            record_text_error(parsed.error.path + ": " + parsed.error.message,
                              error_message,
                              error_message_capacity);
            return static_cast<std::int32_t>(NativeTextMeasurementStatus::InvalidArgument);
        }
        auto renderer = watermark::core::InfoBarTextRenderer::create();
        if (!renderer.succeeded()) {
            record_text_error(renderer.error().message, error_message, error_message_capacity);
            return static_cast<std::int32_t>(NativeTextMeasurementStatus::MeasurementFailed);
        }
        watermark::core::InfoBarTextRenderDiagnostics diagnostics;
        const auto result = renderer.value().measure(*parsed.item, diagnostics);
        if (!result.succeeded()) {
            record_text_error(result.error().message, error_message, error_message_capacity);
        }
        return static_cast<std::int32_t>(to_status(result, output));
    } catch (const std::exception &exception) {
        record_text_error(exception.what(), error_message, error_message_capacity);
        return static_cast<std::int32_t>(NativeTextMeasurementStatus::MeasurementFailed);
    } catch (...) {
        record_text_error("Text measurement failed.", error_message, error_message_capacity);
        return static_cast<std::int32_t>(NativeTextMeasurementStatus::MeasurementFailed);
    }
}

extern "C" std::int32_t
watermark_measure_text_fallback_v5_utf8(const char                             *text_item_json_utf8,
                                        watermark::core::NativeTextMeasurement *output,
                                        char         *diagnostics_json_utf8,
                                        std::uint64_t diagnostics_capacity,
                                        char         *error_message,
                                        std::uint64_t error_message_capacity) noexcept
{
    using watermark::core::NativeTextMeasurementStatus;
    diag::clear_last_error();
    const auto error_buffer_valid =
        (error_message != nullptr || error_message_capacity == 0)
        && error_message_capacity <= std::numeric_limits<std::size_t>::max();
    const auto diagnostics_buffer_valid =
        diagnostics_json_utf8 != nullptr && diagnostics_capacity != 0
        && diagnostics_capacity <= std::numeric_limits<std::size_t>::max();
    if (error_buffer_valid) {
        copy_error({}, error_message, error_message_capacity);
    }
    if (diagnostics_buffer_valid) {
        diagnostics_json_utf8[0] = '\0';
    }
    if (output != nullptr) {
        *output = {};
    }
    if (text_item_json_utf8 == nullptr || output == nullptr || !error_buffer_valid
        || !diagnostics_buffer_valid) {
        record_text_error("Invalid text measurement arguments.",
                          error_buffer_valid ? error_message : nullptr,
                          error_buffer_valid ? error_message_capacity : 0);
        return static_cast<std::int32_t>(NativeTextMeasurementStatus::InvalidArgument);
    }
    try {
        auto parsed = watermark::core::parse_native_text_measurement_item(text_item_json_utf8);
        if (!parsed.succeeded()) {
            record_text_error(parsed.error.path + ": " + parsed.error.message,
                              error_message,
                              error_message_capacity);
            return static_cast<std::int32_t>(NativeTextMeasurementStatus::InvalidArgument);
        }
        auto renderer = watermark::core::InfoBarTextRenderer::create();
        if (!renderer.succeeded()) {
            record_text_error(renderer.error().message, error_message, error_message_capacity);
            return static_cast<std::int32_t>(NativeTextMeasurementStatus::MeasurementFailed);
        }
        watermark::core::InfoBarTextRenderDiagnostics diagnostics;
        const auto result = renderer.value().measure(*parsed.item, diagnostics);
        if (!result.succeeded()) {
            record_text_error(result.error().message, error_message, error_message_capacity);
            return static_cast<std::int32_t>(NativeTextMeasurementStatus::MeasurementFailed);
        }
        auto fallback_json = nlohmann::json::array();
        for (const auto &fallback : diagnostics.fallbacks) {
            fallback_json.push_back({
                {"text", fallback.text},
                {"fontPath", fallback.font_path},
                {"fontFaceIndex", fallback.font_face_index},
            });
        }
        const auto json = nlohmann::json{{"fallbacks", std::move(fallback_json)}}.dump();
        if (json.size() >= diagnostics_capacity) {
            record_text_error("The fallback diagnostics buffer is too small; required capacity: "
                                  + std::to_string(json.size() + 1) + " bytes.",
                              error_message,
                              error_message_capacity);
            return static_cast<std::int32_t>(NativeTextMeasurementStatus::MeasurementFailed);
        }
        std::memcpy(diagnostics_json_utf8, json.c_str(), json.size() + 1);
        return static_cast<std::int32_t>(to_status(result, output));
    } catch (const std::exception &exception) {
        record_text_error(exception.what(), error_message, error_message_capacity);
        return static_cast<std::int32_t>(NativeTextMeasurementStatus::MeasurementFailed);
    } catch (...) {
        record_text_error("Text measurement failed.", error_message, error_message_capacity);
        return static_cast<std::int32_t>(NativeTextMeasurementStatus::MeasurementFailed);
    }
}

extern "C" void watermark_set_text_log_sink(WatermarkTextLogSinkCallback callback) noexcept
{
    diag::set_log_sink(callback);
}

extern "C" void watermark_set_text_minimum_log_level(std::uint32_t minimum_level) noexcept
{
    diag::set_minimum_log_level_raw(minimum_level);
}

extern "C" std::uint32_t watermark_get_last_text_error_utf8(char         *buffer,
                                                            std::uint32_t capacity) noexcept
{
    return diag::copy_last_error_utf8(buffer, capacity);
}
