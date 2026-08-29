#include <cmath>
#include <cstdint>
#include <filesystem>
#include <string>

#include "watermark_core/text_measurement_api.h"

namespace {

[[nodiscard]] bool approximately_equal(double left, double right) {
    return std::abs(left - right) <= 0.000001;
}

[[nodiscard]] bool measures_utf8_through_the_native_api(const std::string& font_path) {
    watermark::core::NativeTextMeasurement first {};
    watermark::core::NativeTextMeasurement second {};
    const auto first_status = watermark_measure_text_utf8(
        font_path.c_str(),
        "SIGMA + SONY × LEICA",
        24.0,
        &first);
    const auto second_status = watermark_measure_text_utf8(
        font_path.c_str(),
        "SIGMA + SONY × LEICA",
        24.0,
        &second);
    return first_status == static_cast<std::int32_t>(watermark::core::NativeTextMeasurementStatus::Success)
        && second_status == static_cast<std::int32_t>(watermark::core::NativeTextMeasurementStatus::Success)
        && first.advance_width_px > 0.0
        && first.line_height_px > 0.0
        && first.glyph_count > 0
        && first.has_ink != 0
        && std::isfinite(first.ink_left_px)
        && std::isfinite(first.ink_top_px)
        && std::isfinite(first.ink_right_px)
        && std::isfinite(first.ink_bottom_px)
        && first.ink_right_px > first.ink_left_px
        && first.ink_bottom_px > first.ink_top_px
        && approximately_equal(first.advance_width_px, second.advance_width_px)
        && approximately_equal(first.line_height_px, second.line_height_px)
        && first.has_ink == second.has_ink
        && approximately_equal(first.ink_left_px, second.ink_left_px)
        && approximately_equal(first.ink_top_px, second.ink_top_px)
        && approximately_equal(first.ink_right_px, second.ink_right_px)
        && approximately_equal(first.ink_bottom_px, second.ink_bottom_px)
        && first.glyph_count == second.glyph_count;
}

[[nodiscard]] bool rejects_invalid_arguments(const std::string& font_path) {
    watermark::core::NativeTextMeasurement measurement {};
    const auto null_text = watermark_measure_text_utf8(font_path.c_str(), nullptr, 24.0, &measurement);
    const auto null_output = watermark_measure_text_utf8(font_path.c_str(), "Text", 24.0, nullptr);
    const auto zero_size = watermark_measure_text_utf8(font_path.c_str(), "Text", 0.0, &measurement);
    return null_text == static_cast<std::int32_t>(watermark::core::NativeTextMeasurementStatus::InvalidArgument)
        && null_output == static_cast<std::int32_t>(watermark::core::NativeTextMeasurementStatus::InvalidArgument)
        && zero_size == static_cast<std::int32_t>(watermark::core::NativeTextMeasurementStatus::MeasurementFailed);
}

}  // namespace

int main(int argument_count, char* arguments[]) {
    if (argument_count != 2) {
        return 1;
    }

    const std::string font_path(arguments[1]);
    if (!std::filesystem::exists(std::filesystem::u8path(font_path))) {
        return 2;
    }

    if (!measures_utf8_through_the_native_api(font_path)) {
        return 3;
    }

    if (!rejects_invalid_arguments(font_path)) {
        return 4;
    }

    return 0;
}
