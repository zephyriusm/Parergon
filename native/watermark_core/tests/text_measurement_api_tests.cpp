#include <cmath>
#include <cstdint>
#include <filesystem>
#include <string>

#include "watermark_core/text_measurement_api.h"

namespace {

[[nodiscard]] bool approximately_equal(double left, double right)
{
    return std::abs(left - right) <= 0.000001;
}

[[nodiscard]] bool measures_utf8_through_the_native_api(const std::string &font_path)
{
    watermark::core::NativeTextMeasurement first{};
    watermark::core::NativeTextMeasurement second{};
    const auto                             first_status =
        watermark_measure_text_utf8(font_path.c_str(), "SIGMA + SONY × LEICA", 24.0, &first);
    const auto second_status =
        watermark_measure_text_utf8(font_path.c_str(), "SIGMA + SONY × LEICA", 24.0, &second);
    return first_status
               == static_cast<std::int32_t>(watermark::core::NativeTextMeasurementStatus::Success)
           && second_status
                  == static_cast<std::int32_t>(
                      watermark::core::NativeTextMeasurementStatus::Success)
           && first.advance_width_px > 0.0 && first.line_height_px > 0.0 && first.glyph_count > 0
           && first.has_ink != 0 && std::isfinite(first.ink_left_px)
           && std::isfinite(first.ink_top_px) && std::isfinite(first.ink_right_px)
           && std::isfinite(first.ink_bottom_px) && first.ink_right_px > first.ink_left_px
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

[[nodiscard]] bool rejects_invalid_arguments(const std::string &font_path)
{
    watermark::core::NativeTextMeasurement measurement{};
    const auto                             null_text =
        watermark_measure_text_utf8(font_path.c_str(), nullptr, 24.0, &measurement);
    const auto null_output = watermark_measure_text_utf8(font_path.c_str(), "Text", 24.0, nullptr);
    const auto zero_size =
        watermark_measure_text_utf8(font_path.c_str(), "Text", 0.0, &measurement);
    return null_text
               == static_cast<std::int32_t>(
                   watermark::core::NativeTextMeasurementStatus::InvalidArgument)
           && null_output
                  == static_cast<std::int32_t>(
                      watermark::core::NativeTextMeasurementStatus::InvalidArgument)
           && zero_size
                  == static_cast<std::int32_t>(
                      watermark::core::NativeTextMeasurementStatus::MeasurementFailed);
}

[[nodiscard]] bool
preserves_old_apis_and_measures_independent_synthetic_styles(const std::string &font_path)
{
    watermark::core::NativeTextMeasurement old_regular{};
    watermark::core::NativeTextMeasurement old_oblique{};
    watermark::core::NativeTextMeasurement regular{};
    watermark::core::NativeTextMeasurement oblique{};
    watermark::core::NativeTextMeasurement bold{};
    watermark::core::NativeTextMeasurement combined{};
    constexpr auto                         face_index = 4 << 16;
    if (watermark_measure_text_face_utf8(font_path.c_str(), face_index, "HHHH", 48.0, &old_regular)
            != 0
        || watermark_measure_text_styled_utf8(
               font_path.c_str(), face_index, 1, "HHHH", 48.0, &old_oblique)
               != 0
        || watermark_measure_text_styled_v3_utf8(
               font_path.c_str(), face_index, 0, 0, "HHHH", 48.0, &regular)
               != 0
        || watermark_measure_text_styled_v3_utf8(
               font_path.c_str(), face_index, 1, 0, "HHHH", 48.0, &oblique)
               != 0
        || watermark_measure_text_styled_v3_utf8(
               font_path.c_str(), face_index, 0, 1, "HHHH", 48.0, &bold)
               != 0
        || watermark_measure_text_styled_v3_utf8(
               font_path.c_str(), face_index, 1, 1, "HHHH", 48.0, &combined)
               != 0) {
        return false;
    }
    for (const auto *styled : {&oblique, &bold, &combined}) {
        if (!approximately_equal(regular.advance_width_px, styled->advance_width_px)
            || !approximately_equal(regular.ascender_px, styled->ascender_px)
            || !approximately_equal(regular.descender_px, styled->descender_px)
            || !approximately_equal(regular.line_height_px, styled->line_height_px)
            || regular.glyph_count != styled->glyph_count || styled->has_ink == 0) {
            return false;
        }
    }
    if (!approximately_equal(old_regular.advance_width_px, regular.advance_width_px)
        || !approximately_equal(old_regular.ink_left_px, regular.ink_left_px)
        || !approximately_equal(old_regular.ink_top_px, regular.ink_top_px)
        || !approximately_equal(old_regular.ink_right_px, regular.ink_right_px)
        || !approximately_equal(old_regular.ink_bottom_px, regular.ink_bottom_px)
        || !approximately_equal(old_oblique.ink_right_px, oblique.ink_right_px)
        || !approximately_equal(old_oblique.ink_top_px, oblique.ink_top_px)
        || bold.ink_right_px <= regular.ink_right_px
        || combined.ink_right_px <= oblique.ink_right_px
        || combined.ink_right_px <= bold.ink_right_px) {
        return false;
    }
    for (const auto invalid_style : {-1, 2}) {
        if (watermark_measure_text_styled_v3_utf8(
                font_path.c_str(), 0, 0, invalid_style, "Text", 24.0, &regular)
                != static_cast<std::int32_t>(
                    watermark::core::NativeTextMeasurementStatus::InvalidArgument)
            || watermark_measure_text_styled_v3_utf8(
                   font_path.c_str(), 0, invalid_style, 0, "Text", 24.0, &regular)
                   != static_cast<std::int32_t>(
                       watermark::core::NativeTextMeasurementStatus::InvalidArgument)) {
            return false;
        }
    }
    return watermark_measure_text_styled_v3_utf8(
               font_path.c_str(), -1, 0, 1, "Text", 24.0, &regular)
               == static_cast<std::int32_t>(
                   watermark::core::NativeTextMeasurementStatus::InvalidArgument)
           && watermark_measure_text_styled_v3_utf8(
                  font_path.c_str(), 0, 0, 1, nullptr, 24.0, &regular)
                  == static_cast<std::int32_t>(
                      watermark::core::NativeTextMeasurementStatus::InvalidArgument)
           && watermark_measure_text_styled_v3_utf8(
                  font_path.c_str(), 0, 0, 1, "Text", 24.0, nullptr)
                  == static_cast<std::int32_t>(
                      watermark::core::NativeTextMeasurementStatus::InvalidArgument);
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

    if (!measures_utf8_through_the_native_api(font_path)) {
        return 3;
    }

    if (!rejects_invalid_arguments(font_path)) {
        return 4;
    }
    if (!preserves_old_apis_and_measures_independent_synthetic_styles(font_path)) {
        return 10;
    }

    watermark::core::NativeTextMeasurement regular{};
    watermark::core::NativeTextMeasurement bold{};
    const auto                             regular_status = watermark_measure_text_face_utf8(
        font_path.c_str(), 4 << 16, "Watermark 012345", 24.0, &regular);
    const auto bold_status = watermark_measure_text_face_utf8(
        font_path.c_str(), 7 << 16, "Watermark 012345", 24.0, &bold);
    if (regular_status != 0 || bold_status != 0
        || approximately_equal(regular.advance_width_px, bold.advance_width_px)) {
        return 5;
    }
    if (watermark_measure_text_face_utf8(font_path.c_str(), -1, "Text", 24.0, &regular)
        != static_cast<std::int32_t>(
            watermark::core::NativeTextMeasurementStatus::InvalidArgument)) {
        return 6;
    }
    if (watermark_measure_text_face_utf8(font_path.c_str(), 32767 << 16, "Text", 24.0, &regular)
        != static_cast<std::int32_t>(
            watermark::core::NativeTextMeasurementStatus::MeasurementFailed)) {
        return 7;
    }

    watermark::core::NativeTextMeasurement upright{};
    watermark::core::NativeTextMeasurement oblique{};
    watermark::core::NativeTextMeasurement upright_again{};
    if (watermark_measure_text_face_utf8(font_path.c_str(), 4 << 16, "HHHH", 48.0, &upright) != 0
        || watermark_measure_text_styled_utf8(font_path.c_str(), 4 << 16, 1, "HHHH", 48.0, &oblique)
               != 0
        || watermark_measure_text_styled_utf8(
               font_path.c_str(), 4 << 16, 0, "HHHH", 48.0, &upright_again)
               != 0
        || !approximately_equal(upright.advance_width_px, oblique.advance_width_px)
        || oblique.ink_right_px <= upright.ink_right_px
        || !approximately_equal(upright.ink_right_px, upright_again.ink_right_px)
        || !approximately_equal(upright.line_height_px, oblique.line_height_px)
        || upright.glyph_count != oblique.glyph_count) {
        return 8;
    }
    for (const auto invalid_style : {-1, 2}) {
        if (watermark_measure_text_styled_utf8(
                font_path.c_str(), 0, invalid_style, "Text", 24.0, &regular)
            != static_cast<std::int32_t>(
                watermark::core::NativeTextMeasurementStatus::InvalidArgument)) {
            return 9;
        }
    }

    return 0;
}
