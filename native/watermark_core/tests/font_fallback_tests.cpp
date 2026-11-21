#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <iostream>
#include <string>
#include <vector>

#include <nlohmann/json.hpp>

#include "watermark_core/info_bar_text_renderer.h"
#include "watermark_core/pixel_buffer.h"
#include "watermark_core/text_measurement_api.h"

namespace {

using namespace watermark::core;
using Json             = nlohmann::json;
constexpr auto Chinese = "\xE4\xB8\xAD\xE6\x96\x87";

[[nodiscard]] NativeTextInfoBarItem make_item(const std::string &text, const std::string &path)
{
    return NativeTextInfoBarItem{
        .id           = "fallback-test",
        .bounds       = {20.0, 30.0, 1000.0, 100.0},
        .clip_bounds  = {0.0, 0.0, 1200.0, 300.0},
        .text         = text,
        .font_path    = path,
        .color        = {255, 0, 0, 0},
        .font_size_px = 36.0,
    };
}

[[nodiscard]] DecodedImage blank_image()
{
    PixelBuffer pixels(1200, 300, PixelFormat::Rgba8);
    for (std::size_t row = 0; row < pixels.height(); ++row) {
        std::fill(pixels.row(row).begin(), pixels.row(row).end(), std::byte{255});
    }
    return DecodedImage(std::move(pixels), ImageFormat::Png);
}

[[nodiscard]] bool equal_pixels(const DecodedImage &left, const DecodedImage &right)
{
    for (std::size_t row = 0; row < left.pixels().height(); ++row) {
        if (!std::equal(left.pixels().row(row).begin(),
                        left.pixels().row(row).end(),
                        right.pixels().row(row).begin())) {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool close(double left, double right)
{
    return std::abs(left - right) < 0.000001;
}

[[nodiscard]] bool equal_metrics(const TextMeasurement &left, const TextMeasurement &right)
{
    return close(left.advance_width_px, right.advance_width_px)
           && close(left.ascender_px, right.ascender_px)
           && close(left.descender_px, right.descender_px)
           && close(left.line_height_px, right.line_height_px)
           && left.glyph_count == right.glyph_count && left.has_ink == right.has_ink
           && close(left.ink_left_px, right.ink_left_px) && close(left.ink_top_px, right.ink_top_px)
           && close(left.ink_right_px, right.ink_right_px)
           && close(left.ink_bottom_px, right.ink_bottom_px);
}

[[nodiscard]] bool matches_direct_font(InfoBarTextRenderer         &renderer,
                                       const NativeTextInfoBarItem &fallback,
                                       const NativeTextInfoBarItem &direct)
{
    InfoBarTextRenderDiagnostics diagnostics;
    const auto                   measured = renderer.measure(fallback, diagnostics);
    const auto                   expected = renderer.measure(direct, diagnostics);
    if (!measured.succeeded() || !expected.succeeded() || !diagnostics.warnings.empty()
        || !equal_metrics(measured.value(), expected.value())) {
        return false;
    }
    auto actual_pixels   = blank_image();
    auto expected_pixels = blank_image();
    return renderer.render(actual_pixels, fallback, diagnostics).succeeded()
           && renderer.render(expected_pixels, direct, diagnostics).succeeded()
           && diagnostics.warnings.empty() && equal_pixels(actual_pixels, expected_pixels);
}

[[nodiscard]] bool mixed_text_uses_one_baseline(InfoBarTextRenderer &renderer,
                                                const std::string   &latin,
                                                const std::string   &han,
                                                bool                 unavailable_primary,
                                                bool                 chinese_first)
{
    const auto missing      = latin + ".absent";
    auto       chinese      = make_item(Chinese, han);
    chinese.font_face_index = 2;
    auto english            = make_item("AV Hello ", latin);
    auto mixed              = make_item(chinese_first ? std::string(Chinese) + "AV Hello "
                                         : "AV Hello " + std::string(Chinese),
                           unavailable_primary ? missing : latin);
    mixed.font_fallbacks = NativeFontFallbacks{
        .chinese = {{missing}, {latin}, {han, 2}},
        .latin   = {{missing}, {latin}, {han, 2}},
    };
    InfoBarTextRenderDiagnostics diagnostics;
    const auto                   combined        = renderer.measure(mixed, diagnostics);
    const auto                   english_metrics = renderer.measure(english, diagnostics);
    const auto                   chinese_metrics = renderer.measure(chinese, diagnostics);
    if (!combined.succeeded() || !english_metrics.succeeded() || !chinese_metrics.succeeded()
        || !diagnostics.warnings.empty()
        || !close(combined.value().advance_width_px,
                  english_metrics.value().advance_width_px
                      + chinese_metrics.value().advance_width_px)
        || !close(
            combined.value().ascender_px,
            std::max(english_metrics.value().ascender_px, chinese_metrics.value().ascender_px))
        || !close(
            combined.value().descender_px,
            std::min(english_metrics.value().descender_px, chinese_metrics.value().descender_px))) {
        return false;
    }
    const auto baseline = mixed.bounds.y
                          + (mixed.bounds.height - combined.value().line_height_px) / 2.0
                          + combined.value().ascender_px;
    english.bounds.y      = baseline - english_metrics.value().ascender_px;
    english.bounds.height = english_metrics.value().line_height_px;
    chinese.bounds.y      = baseline - chinese_metrics.value().ascender_px;
    chinese.bounds.height = chinese_metrics.value().line_height_px;
    if (chinese_first) {
        english.bounds.x += chinese_metrics.value().advance_width_px;
    } else {
        chinese.bounds.x += english_metrics.value().advance_width_px;
    }
    auto actual   = blank_image();
    auto expected = blank_image();
    return renderer.render(actual, mixed, diagnostics).succeeded()
           && renderer.render(expected, english, diagnostics).succeeded()
           && renderer.render(expected, chinese, diagnostics).succeeded()
           && equal_pixels(actual, expected);
}

[[nodiscard]] bool missing_mark_switches_the_whole_cluster(InfoBarTextRenderer &renderer,
                                                           const std::string   &latin,
                                                           const std::string   &script)
{
    // Find a fixture-supported combining mark absent in the script font. The
    // base q cannot compose into a precomposed accented Latin letter.
    for (std::uint32_t codepoint = 0x0300; codepoint <= 0x036F; ++codepoint) {
        auto text = std::string("q");
        text.push_back(static_cast<char>(0xC0 | (codepoint >> 6)));
        text.push_back(static_cast<char>(0x80 | (codepoint & 0x3F)));
        auto primary           = make_item(text, script);
        primary.font_fallbacks = NativeFontFallbacks{};
        auto direct            = make_item(text, latin);
        direct.font_fallbacks  = NativeFontFallbacks{};
        InfoBarTextRenderDiagnostics diagnostics;
        const auto                   primary_result = renderer.measure(primary, diagnostics);
        const auto                   direct_result  = renderer.measure(direct, diagnostics);
        if (primary_result.succeeded() || !direct_result.succeeded()) {
            continue;
        }
        primary.font_fallbacks->latin.push_back(NativeFontFace{latin});
        diagnostics = {};
        return renderer.measure(primary, diagnostics).succeeded()
               && diagnostics.fallbacks.size() == 1 && diagnostics.fallbacks[0].text == text
               && diagnostics.fallbacks[0].font_path == latin
               && matches_direct_font(renderer, primary, direct);
    }
    return false;
}

[[nodiscard]] bool punctuation_and_common_characters_use_the_context_queue(
    InfoBarTextRenderer &renderer, const std::string &latin, const std::string &han)
{
    for (const auto &text : {std::string(Chinese) + " 012",
                             std::string("012 ") + Chinese,
                             std::string("\xE3\x80\x82")}) {
        auto fallback           = make_item(text, latin + ".absent");
        fallback.font_fallbacks = NativeFontFallbacks{
            .chinese = {{(std::filesystem::path(latin).parent_path() / "fonts.json").string()},
                        {han, 2}},
            .latin   = {{latin}},
        };
        auto direct            = make_item(text, han);
        direct.font_face_index = 2;
        if (!matches_direct_font(renderer, fallback, direct)) {
            return false;
        }
    }
    return true;
}

[[nodiscard]] Json item_json(const std::string &latin, const std::string &han)
{
    const Json rect{{"x", 0}, {"y", 0}, {"width", 1}, {"height", 1}};
    return Json{
        {"type", "text"},
        {"id", "fallback-api"},
        {"bounds", rect},
        {"clipBounds", rect},
        {"text", std::string("AV ") + Chinese},
        {"fontPath", latin},
        {"fontSizePx", 36},
        {"color", "#FF000000"},
        {"fontFallbacks",
         {
             {"chinese", Json::array({{{"fontPath", han}, {"fontFaceIndex", 2}}})},
             {"latin", Json::array({{{"fontPath", latin}}})},
         }},
    };
}

[[nodiscard]] bool api_and_parser_report_exhaustion(const std::string &latin,
                                                    const std::string &han)
{
    auto                   json = item_json(latin, han);
    NativeTextMeasurement  measurement;
    std::array<char, 4096> error{};
    if (watermark_measure_text_fallback_v4_utf8(
            json.dump().c_str(), &measurement, error.data(), error.size())
            != 0
        || error[0] != '\0' || measurement.has_ink == 0 || measurement.glyph_count == 0) {
        return false;
    }
    json["text"] = "   ";
    if (watermark_measure_text_fallback_v4_utf8(
            json.dump().c_str(), &measurement, error.data(), error.size())
            != 0
        || error[0] != '\0' || measurement.has_ink != 0 || measurement.advance_width_px <= 0.0) {
        return false;
    }
    json["text"] = "";
    if (watermark_measure_text_fallback_v4_utf8(
            json.dump().c_str(), &measurement, error.data(), error.size())
            != 1
        || std::string(error.data()).find("$.text") == std::string::npos) {
        return false;
    }
    json["text"]         = "\xF4\x8F\xBF\xBF";
    const auto exhausted = watermark_measure_text_fallback_v4_utf8(
        json.dump().c_str(), &measurement, error.data(), error.size());
    const std::string message(error.data());
    if (exhausted != 2 || message.find("fallback-api") == std::string::npos
        || message.find("U+10FFFF") == std::string::npos
        || message.find(latin) == std::string::npos) {
        return false;
    }
    std::array<char, 4> truncated{'x', 'x', 'x', 'x'};
    if (watermark_measure_text_fallback_v4_utf8(
            json.dump().c_str(), &measurement, truncated.data(), truncated.size())
            != 2
        || truncated.back() != '\0'
        || watermark_measure_text_fallback_v4_utf8(json.dump().c_str(), &measurement, nullptr, 0)
               != 2
        || watermark_measure_text_fallback_v4_utf8(
               nullptr, &measurement, error.data(), error.size())
               != 1
        || watermark_measure_text_fallback_v4_utf8("{}", &measurement, nullptr, 5) != 1) {
        return false;
    }
    json                                                 = item_json(latin, han);
    json["fontFallbacks"]["chinese"][0]["fontFaceIndex"] = -1;
    if (watermark_measure_text_fallback_v4_utf8(
            json.dump().c_str(), &measurement, error.data(), error.size())
            != 1
        || std::string(error.data()).find("fontFaceIndex") == std::string::npos) {
        return false;
    }
    json["fontFallbacks"]["chinese"] = "invalid";
    return watermark_measure_text_fallback_v4_utf8(
               json.dump().c_str(), &measurement, error.data(), error.size())
           == 1;
}

[[nodiscard]] bool successful_fallback_diagnostics_match_selected_faces(
    InfoBarTextRenderer &renderer, const std::string &latin, const std::string &han)
{
    auto item           = make_item(std::string(Chinese) + " AV " + Chinese, latin);
    item.font_fallbacks = NativeFontFallbacks{
        .chinese = {{latin + ".absent"}, {latin}, {han, 2}},
        .latin   = {{latin}},
    };
    InfoBarTextRenderDiagnostics diagnostics;
    if (!renderer.measure(item, diagnostics).succeeded() || diagnostics.fallbacks.size() != 1) {
        return false;
    }
    const auto &fallback = diagnostics.fallbacks[0];
    if (fallback.item_id != item.id || fallback.text != std::string(Chinese) + Chinese
        || fallback.font_path != han || fallback.font_face_index != 2) {
        return false;
    }
    auto                         pixels = blank_image();
    InfoBarTextRenderDiagnostics render_diagnostics;
    if (!renderer.render(pixels, item, render_diagnostics).succeeded()
        || render_diagnostics.fallbacks.size() != 1
        || render_diagnostics.fallbacks[0].text != fallback.text
        || render_diagnostics.fallbacks[0].font_path != fallback.font_path) {
        return false;
    }
    diagnostics = {};
    item.text   = "AV Hello";
    if (!renderer.measure(item, diagnostics).succeeded() || !diagnostics.fallbacks.empty()) {
        return false;
    }
    diagnostics    = {};
    item.text      = std::string(Chinese) + " AV " + Chinese;
    item.font_path = latin + ".absent";
    // The Chinese queue deliberately tries the Latin face first. It can
    // supply the context-inherited space even though the Han clusters retry.
    if (!renderer.measure(item, diagnostics).succeeded() || diagnostics.fallbacks.size() != 2
        || diagnostics.fallbacks[0].font_path != han
        || diagnostics.fallbacks[0].text != std::string(Chinese) + Chinese
        || diagnostics.fallbacks[1].font_path != latin || diagnostics.fallbacks[1].text != " AV ") {
        return false;
    }
    diagnostics = {};
    item.text   = std::string(Chinese) + "\xF4\x8F\xBF\xBF";
    return !renderer.measure(item, diagnostics).succeeded() && diagnostics.fallbacks.empty();
}

[[nodiscard]] bool diagnostics_api_returns_complete_json(const std::string &latin,
                                                         const std::string &han)
{
    auto json                                            = item_json(latin, han);
    json["text"]                                         = std::string(Chinese) + " AV " + Chinese;
    constexpr auto selected_face_index                   = (4 << 16) | 2;
    json["fontFallbacks"]["chinese"][0]["fontFaceIndex"] = selected_face_index;
    NativeTextMeasurement   measurement;
    NativeTextMeasurement   legacy_measurement;
    std::array<char, 4096>  error{};
    std::array<char, 16384> diagnostics{};
    if (watermark_measure_text_fallback_v5_utf8(json.dump().c_str(),
                                                &measurement,
                                                diagnostics.data(),
                                                diagnostics.size(),
                                                error.data(),
                                                error.size())
            != 0
        || error[0] != '\0'
        || watermark_measure_text_fallback_v4_utf8(
               json.dump().c_str(), &legacy_measurement, error.data(), error.size())
               != 0
        || !close(measurement.advance_width_px, legacy_measurement.advance_width_px)
        || measurement.glyph_count != legacy_measurement.glyph_count) {
        return false;
    }
    const auto parsed   = Json::parse(diagnostics.data(), nullptr, false);
    const auto expected = Json{{"fallbacks",
                                Json::array({{
                                    {"text", std::string(Chinese) + Chinese},
                                    {"fontPath", han},
                                    {"fontFaceIndex", selected_face_index},
                                }})}};
    if (parsed != expected) {
        return false;
    }
    const auto        length = std::string(diagnostics.data()).size();
    std::vector<char> exact(length + 1);
    if (watermark_measure_text_fallback_v5_utf8(
            json.dump().c_str(), &measurement, exact.data(), exact.size(), nullptr, 0)
            != 0
        || Json::parse(exact.data()) != expected
        || watermark_measure_text_fallback_v5_utf8(
               json.dump().c_str(), &measurement, exact.data(), length, error.data(), error.size())
               != 2
        || exact[0] != '\0' || measurement.glyph_count != 0
        || std::string(error.data()).find(std::to_string(length + 1)) == std::string::npos) {
        return false;
    }
    std::array<char, 1> tiny{'x'};
    if (watermark_measure_text_fallback_v5_utf8(
            json.dump().c_str(), &measurement, tiny.data(), tiny.size(), error.data(), error.size())
            != 2
        || tiny[0] != '\0'
        || watermark_measure_text_fallback_v5_utf8(
               json.dump().c_str(), &measurement, nullptr, 0, error.data(), error.size())
               != 1
        || watermark_measure_text_fallback_v5_utf8(nullptr,
                                                   &measurement,
                                                   diagnostics.data(),
                                                   diagnostics.size(),
                                                   error.data(),
                                                   error.size())
               != 1
        || watermark_measure_text_fallback_v5_utf8(json.dump().c_str(),
                                                   &measurement,
                                                   diagnostics.data(),
                                                   diagnostics.size(),
                                                   nullptr,
                                                   1)
               != 1) {
        return false;
    }
    json["text"] = "AV";
    if (watermark_measure_text_fallback_v5_utf8(json.dump().c_str(),
                                                &measurement,
                                                diagnostics.data(),
                                                diagnostics.size(),
                                                error.data(),
                                                error.size())
            != 0
        || Json::parse(diagnostics.data()) != Json{{"fallbacks", Json::array()}}) {
        return false;
    }
    json["text"] = std::string(Chinese) + "\xF4\x8F\xBF\xBF";
    return watermark_measure_text_fallback_v5_utf8(json.dump().c_str(),
                                                   &measurement,
                                                   diagnostics.data(),
                                                   diagnostics.size(),
                                                   error.data(),
                                                   error.size())
               == 2
           && diagnostics[0] == '\0' && measurement.glyph_count == 0
           && std::string(error.data()).find("U+10FFFF") != std::string::npos;
}

} // namespace

int main(int count, char *arguments[])
{
    if (count != 4) {
        return 1;
    }
    const std::string latin(arguments[1]);
    const std::string han(arguments[2]);
    const std::string script(arguments[3]);
    auto              result = InfoBarTextRenderer::create();
    if (!result.succeeded()) {
        return 2;
    }
    auto renderer = std::move(result).take_value();
    if (!mixed_text_uses_one_baseline(renderer, latin, han, false, false)
        || !mixed_text_uses_one_baseline(renderer, latin, han, true, false)
        || !mixed_text_uses_one_baseline(renderer, latin, han, true, true)) {
        std::cerr << "Mixed fallback metrics or baseline pixels differ.\n";
        return 3;
    }
    auto direct             = make_item(Chinese, han);
    direct.font_face_index  = 2;
    direct.synthetic_italic = true;
    direct.synthetic_bold   = true;
    auto styled             = make_item(Chinese, latin);
    styled.font_fallbacks   = NativeFontFallbacks{.chinese = {{han, 2, true, true}}};
    if (!matches_direct_font(renderer, styled, direct)) {
        std::cerr << "Fallback styles differ from the direct face.\n";
        return 4;
    }
    if (!missing_mark_switches_the_whole_cluster(renderer, latin, script)) {
        std::cerr << "Combining cluster fallback differs from the direct face.\n";
        return 5;
    }
    if (!api_and_parser_report_exhaustion(latin, han)) {
        std::cerr << "Fallback API or parser diagnostics failed.\n";
        return 6;
    }
    if (!punctuation_and_common_characters_use_the_context_queue(renderer, latin, han)) {
        std::cerr << "Punctuation or common-character fallback selected the wrong queue.\n";
        return 8;
    }
    if (!successful_fallback_diagnostics_match_selected_faces(renderer, latin, han)) {
        std::cerr << "Successful fallback diagnostics differ from the selected faces.\n";
        return 9;
    }
    if (!diagnostics_api_returns_complete_json(latin, han)) {
        std::cerr << "Fallback diagnostics API returned incorrect or incomplete JSON.\n";
        return 10;
    }
    InfoBarTextRenderDiagnostics diagnostics;
    auto                         exhausted = make_item("\xF4\x8F\xBF\xBF", latin);
    exhausted.font_fallbacks               = NativeFontFallbacks{
                      .latin = {{latin + ".absent"}, {han, 2}},
    };
    auto       pixels   = blank_image();
    const auto measured = renderer.measure(exhausted, diagnostics);
    const auto rendered = renderer.render(pixels, exhausted, diagnostics);
    if (measured.succeeded() || rendered.succeeded() || !diagnostics.warnings.empty()
        || measured.error().message != rendered.error().message
        || measured.error().message.find(han) == std::string::npos
        || measured.error().message.find(".absent") == std::string::npos) {
        return 7;
    }
    return 0;
}
