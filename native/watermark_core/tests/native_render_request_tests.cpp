#include <cmath>
#include <cstddef>
#include <cstdint>
#include <string>
#include <string_view>
#include <variant>

#include "watermark_core/native_render_request.h"

namespace {

using watermark::core::FrameSideType;
using watermark::core::NativeBackgroundMode;
using watermark::core::NativeConnectorInfoBarItem;
using watermark::core::NativeConnectorRenderKind;
using watermark::core::NativeDividerInfoBarItem;
using watermark::core::NativeImageFormat;
using watermark::core::NativeLogoFormat;
using watermark::core::NativeLogoInfoBarItem;
using watermark::core::NativeRenderRequestParseErrorCode;
using watermark::core::NativeTextInfoBarItem;
using watermark::core::RenderRequestEncoding;
using watermark::core::RenderRequestEnvelope;

constexpr std::string_view k_valid_render_request = R"json(
{
  "contractVersion": 13,
  "input": {
    "path": "C:/input.png",
    "format": "png",
    "pixelSize": { "width": 1000, "height": 500 }
  },
  "output": {
    "path": "C:/output.jpg",
    "format": "jpeg",
    "jpegQuality": 95
  },
  "composition": {
    "layout": {
      "canvasSize": { "width": 1080, "height": 700 },
      "imageBounds": { "x": 40, "y": 40, "width": 1000, "height": 500 },
      "frame": {
        "top": { "type": "border", "bounds": { "x": 40, "y": 0, "width": 1000, "height": 40 }, "color": "#FFFFFFFF", "placementId": null },
        "right": { "type": "border", "bounds": { "x": 1040, "y": 0, "width": 40, "height": 700 }, "color": "#FFFFFFFF", "placementId": null },
        "bottom": { "type": "infoBar", "bounds": { "x": 40, "y": 540, "width": 1000, "height": 160 }, "color": null, "placementId": "frame.bottom" },
        "left": { "type": "border", "bounds": { "x": 0, "y": 0, "width": 40, "height": 700 }, "color": "#FFFFFFFF", "placementId": null }
      },
      "overlays": []
    },
    "infoBarPlacements": [
      {
        "id": "frame.bottom",
        "backgroundColor": "#FFFFFFFF",
        "items": [
          {
            "type": "logo",
            "id": "primary-logo",
            "bounds": { "x": 470, "y": 595, "width": 100, "height": 50 },
            "clipBounds": { "x": 40, "y": 540, "width": 1000, "height": 160 },
            "logo": {
              "assetId": "brand.nikon",
              "resourcePath": "C:/app/assets/logos/nikon.png",
              "format": "png",
              "intrinsicSize": { "widthPx": 2500, "heightPx": 2500 }
            }
          },
          {
            "type": "divider",
            "id": "metadata-divider",
            "bounds": { "x": 582, "y": 564, "width": 2, "height": 112 },
            "clipBounds": { "x": 40, "y": 540, "width": 1000, "height": 160 },
            "color": "#FFD2D2D7"
          },
          {
            "type": "connector",
            "id": "primitive-connector",
            "bounds": { "x": 590, "y": 564, "width": 2, "height": 112 },
            "clipBounds": { "x": 40, "y": 540, "width": 1000, "height": 160 },
            "renderKind": "primitiveVerticalLine",
            "color": "#FFD2D2D7"
          },
          {
            "type": "connector",
            "id": "logo-connector",
            "bounds": { "x": 600, "y": 570, "width": 30, "height": 80 },
            "clipBounds": { "x": 40, "y": 540, "width": 1000, "height": 160 },
            "renderKind": "glyph",
            "color": "#FF202124",
            "symbol": "A&B",
            "fontPath": "C:/app/assets/fonts/PingFangSC-Regular.ttf",
            "fontSizePx": 80
          },
          {
            "type": "text",
            "id": "shooting-params",
            "bounds": { "x": 800, "y": 570, "width": 200, "height": 16 },
            "clipBounds": { "x": 40, "y": 540, "width": 1000, "height": 80 },
            "text": "50mm  f/2.8",
            "fontPath": "C:/app/assets/fonts/PingFangSC-Regular.ttf",
            "color": "#FF202124",
            "fontSizePx": 16
          }
        ]
      }
    ],
    "background": {
      "mode": "solid",
      "blurIntensity": 0.0
    }
  }
}
)json";

[[nodiscard]] RenderRequestEnvelope make_envelope(
    std::string_view payload,
    std::uint32_t    contract_version = watermark::core::k_render_contract_version)
{
    return RenderRequestEnvelope{
        .contract_version = contract_version,
        .encoding         = RenderRequestEncoding::JsonUtf8,
        .payload          = reinterpret_cast<const std::byte *>(payload.data()),
        .payload_size     = payload.size(),
    };
}

[[nodiscard]] bool
replace_once(std::string &value, std::string_view source, std::string_view replacement)
{
    const auto position = value.find(source);
    if (position == std::string::npos) {
        return false;
    }

    value.replace(position, source.size(), replacement);
    return true;
}

[[nodiscard]] bool selects_font_members_and_rejects_invalid_indices()
{
    std::string payload(k_valid_render_request);
    if (!replace_once(
            payload, "\"fontSizePx\": 80", "\"fontSizePx\": 80, \"fontFaceIndex\": 262146")
        || !replace_once(
            payload,
            "\"fontSizePx\": 16",
            "\"fontSizePx\": 16, \"fontFaceIndex\": 458752, \"syntheticItalic\": true")) {
        return false;
    }
    const auto result = watermark::core::parse_native_render_request(make_envelope(payload));
    if (!result.succeeded() || !result.request.has_value()) {
        return false;
    }
    const auto &items = result.request->composition.info_bars.front().items;
    const auto *glyph = std::get_if<NativeConnectorInfoBarItem>(&items[3]);
    const auto *text  = std::get_if<NativeTextInfoBarItem>(&items[4]);
    if (glyph == nullptr || text == nullptr || glyph->font_face_index != 262146
        || text->font_face_index != 458752 || !text->synthetic_italic) {
        return false;
    }
    for (const auto replacement : {"null", "1", "\"true\"", "{}"}) {
        auto invalid = payload;
        if (!replace_once(invalid,
                          "\"syntheticItalic\": true",
                          std::string("\"syntheticItalic\": ") + replacement)) {
            return false;
        }
        const auto rejected = watermark::core::parse_native_render_request(make_envelope(invalid));
        if (rejected.succeeded()
            || rejected.error.path
                   != "$.composition.infoBarPlacements[0].items[4].syntheticItalic") {
            return false;
        }
    }
    for (const auto replacement : {"-1", "1.5", "2147483648", "null"}) {
        auto invalid = payload;
        if (!replace_once(invalid,
                          "\"fontFaceIndex\": 458752",
                          std::string("\"fontFaceIndex\": ") + replacement)) {
            return false;
        }
        const auto rejected = watermark::core::parse_native_render_request(make_envelope(invalid));
        if (rejected.succeeded()
            || rejected.error.path != "$.composition.infoBarPlacements[0].items[4].fontFaceIndex") {
            return false;
        }
    }
    auto primitive = payload;
    if (!replace_once(primitive,
                      "\"renderKind\": \"primitiveVerticalLine\"",
                      "\"renderKind\": \"primitiveVerticalLine\", \"fontFaceIndex\": 0")) {
        return false;
    }
    return !watermark::core::parse_native_render_request(make_envelope(primitive)).succeeded();
}

[[nodiscard]] bool parses_synthetic_bold_and_rejects_non_boolean_flags()
{
    for (const auto enabled : {false, true}) {
        std::string payload(k_valid_render_request);
        if (!replace_once(
                payload,
                "\"fontSizePx\": 16",
                enabled ? "\"fontSizePx\": 16, \"syntheticBold\": true, \"syntheticItalic\": true"
                        : "\"fontSizePx\": 16, \"syntheticBold\": false")) {
            return false;
        }
        const auto result = watermark::core::parse_native_render_request(make_envelope(payload));
        if (!result.succeeded() || !result.request.has_value()) {
            return false;
        }
        const auto *text = std::get_if<NativeTextInfoBarItem>(
            &result.request->composition.info_bars.front().items[4]);
        if (text == nullptr || text->synthetic_bold != enabled
            || text->synthetic_italic != enabled) {
            return false;
        }
    }
    for (const auto replacement : {"null", "0", "1", "\"true\"", "{}", "[]"}) {
        std::string payload(k_valid_render_request);
        if (!replace_once(payload,
                          "\"fontSizePx\": 16",
                          std::string("\"fontSizePx\": 16, \"syntheticBold\": ") + replacement)) {
            return false;
        }
        const auto result = watermark::core::parse_native_render_request(make_envelope(payload));
        if (result.succeeded()
            || result.error.code != NativeRenderRequestParseErrorCode::InvalidPropertyType
            || result.error.path != "$.composition.infoBarPlacements[0].items[4].syntheticBold") {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool parses_a_complete_v8_final_pixel_request()
{
    const auto result =
        watermark::core::parse_native_render_request(make_envelope(k_valid_render_request));
    if (!result.succeeded() || !result.request.has_value()) {
        return false;
    }

    const auto &request = *result.request;
    if (request.contract_version != watermark::core::k_render_contract_version
        || request.input.format != NativeImageFormat::Png
        || request.output.format != NativeImageFormat::Jpeg || request.output.jpeg_quality != 95
        || request.composition.layout.canvas_size.width != 1080
        || request.composition.layout.canvas_size.height != 700
        || request.composition.layout.image_bounds.x != 40
        || request.composition.layout.image_bounds.y != 40
        || request.composition.layout.bottom.type != FrameSideType::InfoBar
        || request.composition.layout.bottom.info_bar_id != "frame.bottom"
        || request.composition.info_bars.size() != 1
        || request.composition.background.mode != NativeBackgroundMode::Solid
        || request.composition.background.blur_intensity != 0.0) {
        return false;
    }

    const auto &info_bar = request.composition.info_bars.front();
    if (info_bar.id != "frame.bottom" || info_bar.items.size() != 5) {
        return false;
    }

    const auto *logo      = std::get_if<NativeLogoInfoBarItem>(&info_bar.items[0]);
    const auto *divider   = std::get_if<NativeDividerInfoBarItem>(&info_bar.items[1]);
    const auto *primitive = std::get_if<NativeConnectorInfoBarItem>(&info_bar.items[2]);
    const auto *glyph     = std::get_if<NativeConnectorInfoBarItem>(&info_bar.items[3]);
    const auto *text      = std::get_if<NativeTextInfoBarItem>(&info_bar.items[4]);
    if (logo == nullptr || divider == nullptr || primitive == nullptr || glyph == nullptr
        || text == nullptr) {
        return false;
    }

    return logo->logo.asset_id == "brand.nikon"
           && logo->logo.resource_path == "C:/app/assets/logos/nikon.png"
           && logo->logo.format == NativeLogoFormat::Png
           && logo->logo.intrinsic_size.width_px == 2500.0
           && logo->logo.intrinsic_size.height_px == 2500.0 && logo->bounds.width == 100.0
           && divider->color.alpha == 255 && divider->color.red == 210
           && primitive->render_kind == NativeConnectorRenderKind::PrimitiveVerticalLine
           && !primitive->symbol.has_value()
           && glyph->render_kind == NativeConnectorRenderKind::Glyph && glyph->symbol == "A&B"
           && glyph->font_size_px == 80.0 && text->font_size_px == 16.0 && text->color.alpha == 255
           && text->color.red == 32 && text->color.green == 33 && text->color.blue == 36
           && !text->synthetic_italic && !text->synthetic_bold;
}

[[nodiscard]] bool accepts_space_connectors_and_rejects_empty_or_control_text()
{
    std::string payload(k_valid_render_request);
    if (!replace_once(payload, "\"symbol\": \"A&B\"", "\"symbol\": \" \"")) {
        return false;
    }
    const auto parsed = watermark::core::parse_native_render_request(make_envelope(payload));
    if (!parsed.succeeded()
        || std::get<NativeConnectorInfoBarItem>(parsed.request->composition.info_bars[0].items[3])
                   .symbol
               != " ") {
        return false;
    }
    for (const auto invalid_text : {"", "\\t", "\\n", "\\u007f"}) {
        auto invalid = payload;
        if (!replace_once(
                invalid, "\"symbol\": \" \"", std::string("\"symbol\": \"") + invalid_text + "\"")
            || watermark::core::parse_native_render_request(make_envelope(invalid)).succeeded()) {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool accepts_final_sidebar_and_overlay_placements()
{
    constexpr std::string_view request = R"json(
{
  "contractVersion": 13,
  "input": { "path": "C:/input.png", "format": "png", "pixelSize": { "width": 1000, "height": 500 } },
  "output": { "path": "C:/output.png", "format": "png" },
  "composition": {
    "layout": {
      "canvasSize": { "width": 1100, "height": 500 },
      "imageBounds": { "x": 0, "y": 0, "width": 1000, "height": 500 },
      "frame": {
        "top": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
        "right": { "type": "infoBar", "bounds": { "x": 1000, "y": 0, "width": 100, "height": 500 }, "color": null, "placementId": "frame.right" },
        "bottom": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
        "left": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null }
      },
      "overlays": [
        { "id": "camera-overlay", "bounds": { "x": 800, "y": 420, "width": 200, "height": 50 }, "placementId": "overlay.camera" }
      ]
    },
    "infoBarPlacements": [
      { "id": "frame.right", "backgroundColor": "#FFFFFFFF", "items": [] },
      { "id": "overlay.camera", "backgroundColor": null, "items": [] }
    ],
    "background": {
      "mode": "image",
      "blurIntensity": 1.0
    }
  }
}
)json";

    const auto result = watermark::core::parse_native_render_request(make_envelope(request));
    return result.succeeded() && result.request.has_value()
           && result.request->composition.layout.right.bounds.x == 1000
           && result.request->composition.layout.overlays.size() == 1
           && result.request->composition.layout.overlays.front().bounds.y == 420
           && result.request->composition.background.mode == NativeBackgroundMode::Image
           && result.request->composition.background.blur_intensity == 1.0;
}

[[nodiscard]] bool validates_full_canvas_solid_color()
{
    std::string solid(k_valid_render_request);
    if (!replace_once(solid,
                      "\"blurIntensity\": 0.0",
                      "\"blurIntensity\": 0.0, \"solidColor\": \"#FF000000\"")) {
        return false;
    }
    const auto accepted = watermark::core::parse_native_render_request(make_envelope(solid));
    if (!accepted.succeeded() || !accepted.request.has_value()
        || !accepted.request->composition.background.solid_color.has_value()
        || accepted.request->composition.background.solid_color->red != 0) {
        return false;
    }

    std::string transparent(solid);
    std::string image(solid);
    if (!replace_once(transparent, "#FF000000", "#80000000")
        || !replace_once(image, "\"mode\": \"solid\"", "\"mode\": \"image\"")) {
        return false;
    }
    const auto invalid_alpha =
        watermark::core::parse_native_render_request(make_envelope(transparent));
    const auto invalid_mode = watermark::core::parse_native_render_request(make_envelope(image));
    return !invalid_alpha.succeeded()
           && invalid_alpha.error.path == "$.composition.background.solidColor"
           && !invalid_mode.succeeded()
           && invalid_mode.error.path == "$.composition.background.solidColor";
}

[[nodiscard]] bool accepts_photo_scaling_and_logo_tint()
{
    std::string request(k_valid_render_request);
    if (!replace_once(
            request,
            "\"composition\": {\n    \"layout\": {",
            "\"composition\": {\n    \"photo\": { \"cornerRadiusPx\": 20.0 },\n    \"layout\": {")
        || !replace_once(
            request,
            "\"imageBounds\": { \"x\": 40, \"y\": 40, \"width\": 1000, \"height\": 500 }",
            "\"imageBounds\": { \"x\": 40, \"y\": 40, \"width\": 500, \"height\": 250 }")
        || !replace_once(request,
                         "\"intrinsicSize\": { \"widthPx\": 2500, \"heightPx\": 2500 }",
                         "\"intrinsicSize\": { \"widthPx\": 2500, \"heightPx\": 2500 },\n          "
                         "    \"tintColor\": \"#FFFFFFFF\"")) {
        return false;
    }

    const auto result = watermark::core::parse_native_render_request(make_envelope(request));
    if (!result.succeeded() || !result.request.has_value()
        || !result.request->composition.photo.has_value()
        || result.request->composition.photo->corner_radius_px != 20.0) {
        return false;
    }

    const auto *logo = std::get_if<NativeLogoInfoBarItem>(
        &result.request->composition.info_bars.front().items.front());
    if (logo == nullptr || !logo->logo.tint_color.has_value() || logo->logo.tint_color->alpha != 255
        || logo->logo.tint_color->red != 255 || logo->logo.tint_color->green != 255
        || logo->logo.tint_color->blue != 255) {
        return false;
    }

    std::string invalid_photo(request);
    if (!replace_once(invalid_photo, "\"photo\": { \"cornerRadiusPx\": 20.0 }", "\"photo\": 3")) {
        return false;
    }
    const auto invalid_photo_result =
        watermark::core::parse_native_render_request(make_envelope(invalid_photo));
    return !invalid_photo_result.succeeded()
           && invalid_photo_result.error.code
                  == NativeRenderRequestParseErrorCode::InvalidPropertyType
           && invalid_photo_result.error.path == "$.composition.photo";
}

[[nodiscard]] bool rejects_invalid_background_values()
{
    std::string unknown_mode(k_valid_render_request);
    std::string invalid_blur(k_valid_render_request);
    if (!replace_once(unknown_mode, "\"mode\": \"solid\"", "\"mode\": \"unsupported\"")
        || !replace_once(invalid_blur, "\"blurIntensity\": 0.0", "\"blurIntensity\": 1.1")) {
        return false;
    }

    const auto unknown_mode_result =
        watermark::core::parse_native_render_request(make_envelope(unknown_mode));
    const auto invalid_blur_result =
        watermark::core::parse_native_render_request(make_envelope(invalid_blur));
    return !unknown_mode_result.succeeded()
           && unknown_mode_result.error.code
                  == NativeRenderRequestParseErrorCode::UnsupportedEnumValue
           && unknown_mode_result.error.path == "$.composition.background.mode"
           && !invalid_blur_result.succeeded()
           && invalid_blur_result.error.code
                  == NativeRenderRequestParseErrorCode::InvalidPropertyValue
           && invalid_blur_result.error.path == "$.composition.background.blurIntensity";
}

[[nodiscard]] bool rejects_legacy_contract_versions_and_string_view_overload()
{
    const auto accepted_sv = watermark::core::parse_native_render_request(k_valid_render_request);
    if (!accepted_sv.succeeded() || !accepted_sv.request.has_value()
        || accepted_sv.request->contract_version != 13u) {
        return false;
    }

    for (const auto version : {5u, 7u, 8u, 9u, 10u, 11u, 12u, 14u}) {
        std::string request(k_valid_render_request);
        if (!replace_once(request,
                          "\"contractVersion\": 13",
                          "\"contractVersion\": " + std::to_string(version))) {
            return false;
        }
        const auto envelope_res =
            watermark::core::parse_native_render_request(make_envelope(request, version));
        if (envelope_res.succeeded()
            || envelope_res.error.code != NativeRenderRequestParseErrorCode::InvalidEnvelope) {
            return false;
        }
        const auto sv_res = watermark::core::parse_native_render_request(std::string_view(request));
        if (sv_res.succeeded()
            || sv_res.error.code
                   != NativeRenderRequestParseErrorCode::UnsupportedContractVersion) {
            return false;
        }
    }

    constexpr std::string_view legacy_fields = R"json(
{
  "contractVersion": 13,
  "input": { "path": "C:/input.png", "format": "png", "pixelSize": { "width": 1, "height": 1 } },
  "output": { "path": "C:/output.png", "format": "png" },
  "composition": { "effectiveTemplate": { "canvasReference": "width" }, "infoBars": [] }
}
)json";
    const auto legacy_fields_res =
        watermark::core::parse_native_render_request(make_envelope(legacy_fields));
    return !legacy_fields_res.succeeded()
           && legacy_fields_res.error.code
                  == NativeRenderRequestParseErrorCode::UnsupportedContractVersion;
}

[[nodiscard]] bool rejects_invalid_json_and_color()
{
    const auto  invalid_json = watermark::core::parse_native_render_request(make_envelope("{"));
    std::string invalid_color(k_valid_render_request);
    if (!replace_once(invalid_color, "#FFFFFFFF", "#FFFFFF")) {
        return false;
    }

    const auto color = watermark::core::parse_native_render_request(make_envelope(invalid_color));
    return !invalid_json.succeeded()
           && invalid_json.error.code == NativeRenderRequestParseErrorCode::InvalidJson
           && !color.succeeded()
           && color.error.code == NativeRenderRequestParseErrorCode::InvalidPropertyValue
           && color.error.path == "$.composition.layout.frame.top.color";
}

[[nodiscard]] bool rejects_unknown_type_and_managed_grid_fields()
{
    std::string unknown(k_valid_render_request);
    std::string item_grid(k_valid_render_request);
    std::string plan_grid(k_valid_render_request);
    if (!replace_once(unknown, "\"type\": \"logo\"", "\"type\": \"unsupported\"")
        || !replace_once(
            item_grid, "\"id\": \"primary-logo\",", "\"id\": \"primary-logo\", \"row\": 0,")
        || !replace_once(plan_grid,
                         "\"backgroundColor\": \"#FFFFFFFF\",",
                         "\"backgroundColor\": \"#FFFFFFFF\", \"itemGapPx\": 12,")) {
        return false;
    }

    const auto unknown_result =
        watermark::core::parse_native_render_request(make_envelope(unknown));
    const auto item_grid_result =
        watermark::core::parse_native_render_request(make_envelope(item_grid));
    const auto plan_grid_result =
        watermark::core::parse_native_render_request(make_envelope(plan_grid));
    return !unknown_result.succeeded()
           && unknown_result.error.code == NativeRenderRequestParseErrorCode::UnsupportedItemType
           && !item_grid_result.succeeded()
           && item_grid_result.error.path == "$.composition.infoBarPlacements[0].items[0].row"
           && !plan_grid_result.succeeded()
           && plan_grid_result.error.path == "$.composition.infoBarPlacements[0].itemGapPx";
}

[[nodiscard]] bool rejects_invalid_logo_resolution_and_glyph_fields()
{
    std::string relative_logo(k_valid_render_request);
    std::string incomplete_glyph(k_valid_render_request);
    std::string overlong_glyph(k_valid_render_request);
    if (!replace_once(relative_logo,
                      "\"resourcePath\": \"C:/app/assets/logos/nikon.png\"",
                      "\"resourcePath\": \"assets/logos/nikon.png\"")
        || !replace_once(incomplete_glyph,
                         "\"fontPath\": \"C:/app/assets/fonts/PingFangSC-Regular.ttf\",\n          "
                         "  \"fontSizePx\": 80",
                         "\"fontSizePx\": 80")
        || !replace_once(overlong_glyph,
                         "\"symbol\": \"A&B\"",
                         "\"symbol\": \"AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA\"")) {
        return false;
    }

    const auto relative_logo_result =
        watermark::core::parse_native_render_request(make_envelope(relative_logo));
    const auto incomplete_glyph_result =
        watermark::core::parse_native_render_request(make_envelope(incomplete_glyph));
    const auto overlong_glyph_result =
        watermark::core::parse_native_render_request(make_envelope(overlong_glyph));
    return !relative_logo_result.succeeded()
           && relative_logo_result.error.path
                  == "$.composition.infoBarPlacements[0].items[0].logo.resourcePath"
           && !incomplete_glyph_result.succeeded()
           && incomplete_glyph_result.error.code
                  == NativeRenderRequestParseErrorCode::MissingRequiredProperty
           && !overlong_glyph_result.succeeded()
           && overlong_glyph_result.error.path
                  == "$.composition.infoBarPlacements[0].items[3].symbol";
}

[[nodiscard]] bool validates_output_and_final_layout()
{
    std::string png_quality(k_valid_render_request);
    std::string zero_quality(k_valid_render_request);
    std::string invalid_layout(k_valid_render_request);
    std::string unmatched_plan(k_valid_render_request);
    if (!replace_once(png_quality, "\"format\": \"jpeg\"", "\"format\": \"png\"")
        || !replace_once(zero_quality, "\"jpegQuality\": 95", "\"jpegQuality\": 0")
        || !replace_once(
            invalid_layout,
            "\"imageBounds\": { \"x\": 40, \"y\": 40, \"width\": 1000, \"height\": 500 }",
            "\"imageBounds\": { \"x\": 40, \"y\": 40, \"width\": 999, \"height\": 500 }")
        || !replace_once(
            unmatched_plan, "\"id\": \"frame.bottom\"", "\"id\": \"missing.placement\"")) {
        return false;
    }

    const auto png_quality_result =
        watermark::core::parse_native_render_request(make_envelope(png_quality));
    const auto zero_quality_result =
        watermark::core::parse_native_render_request(make_envelope(zero_quality));
    const auto invalid_layout_result =
        watermark::core::parse_native_render_request(make_envelope(invalid_layout));
    const auto unmatched_plan_result =
        watermark::core::parse_native_render_request(make_envelope(unmatched_plan));
    return !png_quality_result.succeeded()
           && png_quality_result.error.path == "$.output.jpegQuality"
           && zero_quality_result.succeeded() && zero_quality_result.request.has_value()
           && zero_quality_result.request->output.jpeg_quality == 0
           && !invalid_layout_result.succeeded()
           && invalid_layout_result.error.code
                  == NativeRenderRequestParseErrorCode::InvalidResolvedLayout
           && !unmatched_plan_result.succeeded()
           && unmatched_plan_result.error.code
                  == NativeRenderRequestParseErrorCode::InvalidResolvedLayout;
}

[[nodiscard]] bool rejects_invalid_envelope_before_parsing()
{
    const RenderRequestEnvelope envelope{
        .contract_version = watermark::core::k_render_contract_version,
        .encoding         = RenderRequestEncoding::JsonUtf8,
        .payload          = nullptr,
        .payload_size     = 1,
    };

    const auto result = watermark::core::parse_native_render_request(envelope);
    return !result.succeeded()
           && result.error.code == NativeRenderRequestParseErrorCode::InvalidEnvelope;
}

[[nodiscard]] bool parses_logo_color_versions_and_validates_their_resources()
{
    const std::string versions = R"json("assetId": "brand.nikon", "preserveColor": true,
        "blackVariant": { "resourcePath": "C:/app/assets/logos/test_black.svg", "format": "svg",
            "intrinsicSize": { "widthPx": 120, "heightPx": 40 } },
        "whiteVariant": { "resourcePath": "C:/app/assets/logos/test_white.svg", "format": "svg",
            "intrinsicSize": { "widthPx": 240, "heightPx": 80 } })json";
    std::string       payload(k_valid_render_request);
    if (!replace_once(payload, "\"assetId\": \"brand.nikon\"", versions)) {
        return false;
    }
    const auto result = watermark::core::parse_native_render_request(make_envelope(payload));
    if (!result.succeeded()) {
        return false;
    }
    const auto &logo =
        std::get<NativeLogoInfoBarItem>(result.request->composition.info_bars[0].items[0]).logo;
    if (!logo.preserve_color || !logo.black_variant.has_value() || !logo.white_variant.has_value()
        || logo.black_variant->format != NativeLogoFormat::Svg
        || logo.black_variant->intrinsic_size.width_px != 120
        || logo.white_variant->intrinsic_size.width_px != 240) {
        return false;
    }
    for (const auto invalid_flag : {"null", "0", "\"true\""}) {
        auto invalid = payload;
        if (!replace_once(invalid,
                          "\"preserveColor\": true",
                          std::string("\"preserveColor\": ") + invalid_flag)) {
            return false;
        }
        const auto parsed = watermark::core::parse_native_render_request(make_envelope(invalid));
        if (parsed.succeeded()
            || parsed.error.path
                   != "$.composition.infoBarPlacements[0].items[0].logo.preserveColor") {
            return false;
        }
    }
    const auto rejects = [&payload](
                             std::string_view from, std::string_view to, std::string_view suffix) {
        auto invalid = payload;
        if (!replace_once(invalid, from, to)) {
            return false;
        }
        const auto parsed = watermark::core::parse_native_render_request(make_envelope(invalid));
        return !parsed.succeeded()
               && parsed.error.path
                      == "$.composition.infoBarPlacements[0].items[0].logo." + std::string(suffix);
    };
    return rejects("\"blackVariant\": {", "\"blackVariant\": 42, \"unused\": {", "blackVariant")
           && rejects("C:/app/assets/logos/test_black.svg",
                      "assets/logos/test_black.svg",
                      "blackVariant.resourcePath")
           && rejects("\"widthPx\": 120", "\"widthPx\": 0", "blackVariant.intrinsicSize")
           && rejects(
               "\"heightPx\": 80", "\"heightPx\": \"bad\"", "whiteVariant.intrinsicSize.heightPx")
           && rejects("\"format\": \"svg\"", "\"format\": \"gif\"", "blackVariant.format");
}

[[nodiscard]] bool parses_optional_rectangle_paint_and_preserves_legacy_dividers()
{
    const auto baseline =
        watermark::core::parse_native_render_request(make_envelope(k_valid_render_request));
    if (!baseline.succeeded()
        || std::get<NativeDividerInfoBarItem>(baseline.request->composition.info_bars[0].items[1])
               .decoration.has_value()) {
        return false;
    }
    std::string payload(k_valid_render_request);
    if (!replace_once(payload,
                      "\"id\": \"metadata-divider\",",
                      "\"id\": \"metadata-divider\", \"decoration\": { \"cornerRadiusPx\": 4.5, "
                      "\"strokeWidthPx\": 0.25, \"strokeColor\": \"#80FF0000\" },")) {
        return false;
    }
    const auto parsed = watermark::core::parse_native_render_request(make_envelope(payload));
    if (!parsed.succeeded()) {
        return false;
    }
    const auto &decoration =
        std::get<NativeDividerInfoBarItem>(parsed.request->composition.info_bars[0].items[1])
            .decoration;
    if (!decoration.has_value() || decoration->corner_radius_px != 4.5
        || decoration->stroke_width_px != 0.25 || !decoration->stroke_color.has_value()
        || decoration->stroke_color->alpha != 128) {
        return false;
    }
    const auto rejects = [&](std::string_view from, std::string_view to, std::string_view field) {
        auto invalid = payload;
        if (!replace_once(invalid, from, to)) {
            return false;
        }
        const auto result = watermark::core::parse_native_render_request(make_envelope(invalid));
        return !result.succeeded()
               && result.error.path
                      == "$.composition.infoBarPlacements[0].items[1].decoration"
                             + std::string(field);
    };
    return rejects("\"cornerRadiusPx\": 4.5", "\"cornerRadiusPx\": -1", ".cornerRadiusPx")
           && rejects("\"strokeWidthPx\": 0.25", "\"strokeWidthPx\": -1", ".strokeWidthPx")
           && rejects("\"cornerRadiusPx\": 4.5", "\"cornerRadiusPx\": \"large\"", ".cornerRadiusPx")
           && rejects("\"strokeColor\": \"#80FF0000\"", "\"strokeColor\": null", ".strokeColor")
           && rejects("\"strokeColor\": \"#80FF0000\"", "\"strokeColor\": \"red\"", ".strokeColor");
}

[[nodiscard]] bool parses_graphic_opacity_without_changing_legacy_defaults()
{
    const auto baseline =
        watermark::core::parse_native_render_request(make_envelope(k_valid_render_request));
    if (!baseline.succeeded()
        || std::get<NativeLogoInfoBarItem>(baseline.request->composition.info_bars[0].items[0])
                   .logo.opacity
               != 1.0) {
        return false;
    }
    std::string payload(k_valid_render_request);
    if (!replace_once(payload,
                      "\"assetId\": \"brand.nikon\"",
                      "\"assetId\": \"brand.nikon\", \"opacity\": 0.5")) {
        return false;
    }
    const auto parsed = watermark::core::parse_native_render_request(make_envelope(payload));
    if (!parsed.succeeded()
        || std::get<NativeLogoInfoBarItem>(parsed.request->composition.info_bars[0].items[0])
                   .logo.opacity
               != 0.5) {
        return false;
    }
    for (const auto value : {"-0.1", "1.1", "null", "\"half\""}) {
        auto invalid = payload;
        if (!replace_once(invalid, "\"opacity\": 0.5", "\"opacity\": " + std::string(value)))
            return false;
        const auto result = watermark::core::parse_native_render_request(make_envelope(invalid));
        if (result.succeeded()
            || result.error.path != "$.composition.infoBarPlacements[0].items[0].logo.opacity")
            return false;
    }
    auto transparent = payload;
    if (!replace_once(transparent, "\"opacity\": 0.5", "\"opacity\": 0"))
        return false;
    const auto zero = watermark::core::parse_native_render_request(make_envelope(transparent));
    return zero.succeeded()
           && std::get<NativeLogoInfoBarItem>(zero.request->composition.info_bars[0].items[0])
                      .logo.opacity
                  == 0.0;
}

[[nodiscard]] bool parses_preview_viewport_and_rejects_it_for_export()
{
    std::string export_payload(k_valid_render_request);
    if (!replace_once(export_payload,
                      "\"composition\": {",
                      "\"composition\": { \"viewport\": { \"virtualCanvasWidthPx\": 1080, "
                      "\"virtualCanvasHeightPx\": 700, "
                      "\"photoBoundsPx\": { \"x\": 40, \"y\": 40, \"width\": 1000, \"height\": 500 }, "
                      "\"originXPx\": 0, \"originYPx\": 520, "
                      "\"outputSize\": { \"width\": 1080, \"height\": 180 } },")) {
        return false;
    }
    const auto rejected_export =
        watermark::core::parse_native_render_request(make_envelope(export_payload));
    if (rejected_export.succeeded()
        || rejected_export.error.code != NativeRenderRequestParseErrorCode::InvalidPropertyValue
        || rejected_export.error.path != "$.composition.viewport") {
        return false;
    }

    constexpr std::string_view k_preview_viewport = R"json(
{
  "viewport": {
    "virtualCanvasWidthPx": 2160.0,
    "virtualCanvasHeightPx": 1400.0,
    "photoBoundsPx": { "x": 80.0, "y": 80.0, "width": 2000.0, "height": 1000.0 },
    "originXPx": 40.0,
    "originYPx": 1060.0,
    "outputSize": { "width": 1080, "height": 170 }
  },
  "layout": {
    "canvasSize": { "width": 1080, "height": 170 },
    "imageBounds": { "x": 0, "y": 0, "width": 1, "height": 1 },
    "frame": {
      "top": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
      "right": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
      "bottom": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
      "left": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null }
    },
    "overlays": []
  },
  "infoBarPlacements": [],
  "background": { "mode": "solid", "blurIntensity": 0.0 }
}
)json";
    const auto parsed = watermark::core::parse_native_preview_composition(
        k_preview_viewport, watermark::core::NativePixelSize{1000, 500});
    if (!parsed.succeeded() || !parsed.composition->viewport.has_value()
        || parsed.composition->viewport->output_size.width != 1080
        || parsed.composition->viewport->output_size.height != 170) {
        return false;
    }

    std::string bad_ratio(k_preview_viewport);
    if (!replace_once(bad_ratio, "\"height\": 1000.0", "\"height\": 800.0")
        || watermark::core::parse_native_preview_composition(
               bad_ratio, watermark::core::NativePixelSize{1000, 500})
               .succeeded()) {
        return false;
    }
    return true;
}

[[nodiscard]] bool parses_and_validates_source_crop_and_proxy_aspect_tolerance()
{
    // 1000x500 source cropped to 1:1 center square (500x500): x=0.25, y=0.0, width=0.5, height=1.0
    std::string cropped(k_valid_render_request);
    if (!replace_once(cropped,
                      "\"composition\": {\n    \"layout\": {",
                      "\"composition\": {\n    \"photo\": { \"cornerRadiusPx\": 8.0, "
                      "\"sourceCrop\": { \"x\": 0.25, \"y\": -0.0, \"width\": 0.5, \"height\": 1.0 } },\n"
                      "    \"layout\": {")
        || !replace_once(cropped,
                         "\"imageBounds\": { \"x\": 40, \"y\": 40, \"width\": 1000, \"height\": 500 }",
                         "\"imageBounds\": { \"x\": 40, \"y\": 40, \"width\": 500, \"height\": 500 }")) {
        return false;
    }
    const auto parsed = watermark::core::parse_native_render_request(make_envelope(cropped));
    if (!parsed.succeeded() || !parsed.request->composition.photo.has_value()
        || !parsed.request->composition.photo->source_crop.has_value()) {
        return false;
    }
    const auto &sc = *parsed.request->composition.photo->source_crop;
    if (sc.x != 0.25 || sc.y != 0.0 || std::signbit(sc.y) || sc.width != 0.5 || sc.height != 1.0) {
        return false;
    }

    // Null sourceCrop is treated as omitted.
    std::string null_crop(k_valid_render_request);
    if (!replace_once(null_crop,
                      "\"composition\": {\n    \"layout\": {",
                      "\"composition\": {\n    \"photo\": { \"cornerRadiusPx\": 0.0, \"sourceCrop\": null },\n"
                      "    \"layout\": {")) {
        return false;
    }
    const auto null_parsed = watermark::core::parse_native_render_request(make_envelope(null_crop));
    if (!null_parsed.succeeded() || !null_parsed.request->composition.photo.has_value()
        || null_parsed.request->composition.photo->source_crop.has_value()) {
        return false;
    }

    // Slight floating-point overshoot within 1e-6 tolerance is accepted and clamped to [0, 1].
    std::string clamped_crop(cropped);
    if (!replace_once(clamped_crop,
                      "{ \"x\": 0.25, \"y\": -0.0, \"width\": 0.5, \"height\": 1.0 }",
                      "{ \"x\": 0.5, \"y\": 0.0, \"width\": 0.5000005, \"height\": 1.0 }")) {
        return false;
    }
    const auto clamped_parsed =
        watermark::core::parse_native_render_request(make_envelope(clamped_crop));
    if (!clamped_parsed.succeeded() || !clamped_parsed.request->composition.photo.has_value()
        || !clamped_parsed.request->composition.photo->source_crop.has_value()
        || clamped_parsed.request->composition.photo->source_crop->width != 0.5) {
        return false;
    }

    // Out-of-bounds rejection.
    for (const auto *bad_crop : {
             "{ \"x\": -0.01, \"y\": 0.0, \"width\": 0.5, \"height\": 1.0 }",
             "{ \"x\": 1.0, \"y\": 0.0, \"width\": 0.1, \"height\": 1.0 }",
             "{ \"x\": 0.5, \"y\": 0.0, \"width\": 0.0, \"height\": 1.0 }",
             "{ \"x\": 0.5, \"y\": 0.0, \"width\": 0.6, \"height\": 1.0 }",
             "{ \"x\": 0.5, \"y\": 0.0, \"width\": 0.500002, \"height\": 1.0 }",
         }) {
        auto invalid = cropped;
        if (!replace_once(invalid,
                          "{ \"x\": 0.25, \"y\": -0.0, \"width\": 0.5, \"height\": 1.0 }",
                          bad_crop)) {
            return false;
        }
        const auto res = watermark::core::parse_native_render_request(make_envelope(invalid));
        if (res.succeeded() || res.error.path != "$.composition.photo.sourceCrop") {
            return false;
        }
    }

    // High-zoom proxy aspect tolerance: 1000x667 proxy (from 6000x4000) with 20% crop zoomed to 4000x2667
    constexpr std::string_view k_proxy_zoom_viewport = R"json(
{
  "photo": {
    "cornerRadiusPx": 0.0,
    "sourceCrop": { "x": 0.4, "y": 0.4, "width": 0.2, "height": 0.2 }
  },
  "viewport": {
    "virtualCanvasWidthPx": 4200.0,
    "virtualCanvasHeightPx": 2867.0,
    "photoBoundsPx": { "x": 100.0, "y": 100.0, "width": 4000.0, "height": 2667.0 },
    "originXPx": 0.0,
    "originYPx": 0.0,
    "outputSize": { "width": 400, "height": 300 }
  },
  "layout": {
    "canvasSize": { "width": 400, "height": 300 },
    "imageBounds": { "x": 0, "y": 0, "width": 1, "height": 1 },
    "frame": {
      "top": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
      "right": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
      "bottom": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
      "left": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null }
    },
    "overlays": []
  },
  "infoBarPlacements": [],
  "background": { "mode": "solid", "blurIntensity": 0.0 }
}
)json";
    const auto zoom_ok = watermark::core::parse_native_preview_composition(
        k_proxy_zoom_viewport, watermark::core::NativePixelSize{1000, 667});
    if (!zoom_ok.succeeded()) {
        return false;
    }

    // Wrong aspect ratio (e.g. 4000x2250 for 3:2 crop) must still be rejected.
    std::string zoom_bad(k_proxy_zoom_viewport);
    if (!replace_once(zoom_bad, "\"height\": 2667.0", "\"height\": 2250.0")) {
        return false;
    }
    const auto zoom_bad_res = watermark::core::parse_native_preview_composition(
        zoom_bad, watermark::core::NativePixelSize{1000, 667});
    return !zoom_bad_res.succeeded();
}

[[nodiscard]] bool parses_and_validates_photo_shadow()
{
    std::string with_shadow(k_valid_render_request);
    if (!replace_once(with_shadow,
                      "\"composition\": {\n    \"layout\": {",
                      "\"composition\": {\n    \"photo\": { \"cornerRadiusPx\": 4.0, "
                      "\"shadow\": { \"blurRadiusPx\": 12.5, \"opacity\": 0.28 } },\n"
                      "    \"layout\": {")) {
        return false;
    }
    const auto parsed = watermark::core::parse_native_render_request(make_envelope(with_shadow));
    if (!parsed.succeeded() || !parsed.request->composition.photo.has_value()
        || !parsed.request->composition.photo->shadow.has_value()
        || parsed.request->composition.photo->shadow->blur_radius_px != 12.5
        || parsed.request->composition.photo->shadow->opacity != 0.28) {
        return false;
    }

    std::string neg_blur(with_shadow);
    std::string high_opacity(with_shadow);
    if (!replace_once(neg_blur, "\"blurRadiusPx\": 12.5", "\"blurRadiusPx\": -1.0")
        || !replace_once(high_opacity, "\"opacity\": 0.28", "\"opacity\": 1.2")) {
        return false;
    }
    const auto neg_res  = watermark::core::parse_native_render_request(make_envelope(neg_blur));
    const auto high_res = watermark::core::parse_native_render_request(make_envelope(high_opacity));
    return !neg_res.succeeded() && neg_res.error.path == "$.composition.photo.shadow.blurRadiusPx"
           && !high_res.succeeded() && high_res.error.path == "$.composition.photo.shadow.opacity";
}

} // namespace

int main()
{
    if (!parses_and_validates_photo_shadow())
        return 21;
    if (!parses_and_validates_source_crop_and_proxy_aspect_tolerance())
        return 20;
    if (!parses_preview_viewport_and_rejects_it_for_export())
        return 19;
    if (!parses_graphic_opacity_without_changing_legacy_defaults())
        return 18;
    if (!parses_optional_rectangle_paint_and_preserves_legacy_dividers()) {
        return 17;
    }
    if (!parses_logo_color_versions_and_validates_their_resources()) {
        return 16;
    }
    if (!parses_synthetic_bold_and_rejects_non_boolean_flags()) {
        return 14;
    }
    if (!selects_font_members_and_rejects_invalid_indices()) {
        return 13;
    }
    if (!parses_a_complete_v8_final_pixel_request()) {
        return 1;
    }

    if (!accepts_space_connectors_and_rejects_empty_or_control_text()) {
        return 15;
    }

    if (!accepts_final_sidebar_and_overlay_placements()) {
        return 2;
    }

    if (!validates_full_canvas_solid_color()) {
        return 12;
    }

    if (!accepts_photo_scaling_and_logo_tint()) {
        return 3;
    }

    if (!rejects_invalid_background_values()) {
        return 4;
    }

    if (!rejects_legacy_contract_versions_and_string_view_overload()) {
        return 5;
    }

    if (!rejects_invalid_json_and_color()) {
        return 7;
    }

    if (!rejects_unknown_type_and_managed_grid_fields()) {
        return 8;
    }

    if (!rejects_invalid_logo_resolution_and_glyph_fields()) {
        return 9;
    }

    if (!validates_output_and_final_layout()) {
        return 10;
    }

    if (!rejects_invalid_envelope_before_parsing()) {
        return 11;
    }

    return 0;
}
