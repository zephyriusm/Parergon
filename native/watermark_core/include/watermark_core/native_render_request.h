#pragma once

#include <cstdint>
#include <optional>
#include <string>
#include <variant>
#include <vector>

#include "watermark_core/image_format.h"
#include "watermark_core/layout_types.h"
#include "watermark_core/render_contract.h"

namespace watermark::core {

using NativeImageFormat = ImageFormat;

enum class NativeLogoFormat : std::uint32_t {
    Png,
    Svg,
    Jpeg,
};

enum class NativeConnectorRenderKind : std::uint32_t {
    PrimitiveVerticalLine,
    Glyph,
};

enum class NativeBackgroundMode : std::uint32_t {
    Solid,
    Image,
};

struct NativePixelSize {
    std::int32_t width;
    std::int32_t height;
};

struct NativeArgbColor {
    std::uint8_t alpha;
    std::uint8_t red;
    std::uint8_t green;
    std::uint8_t blue;
};

struct NativeBackgroundPlan {
    NativeBackgroundMode           mode           = NativeBackgroundMode::Solid;
    double                         blur_intensity = 0.0;
    std::optional<NativeArgbColor> solid_color;
};

struct NativeNormalizedCropRect {
    double x      = 0.0;
    double y      = 0.0;
    double width  = 1.0;
    double height = 1.0;
};

struct NativePhotoShadow {
    double blur_radius_px = 0.0;
    double opacity        = 0.0;
};

struct NativePhotoPlan {
    double                                  corner_radius_px = 0.0;
    std::optional<NativeNormalizedCropRect> source_crop;
    std::optional<NativePhotoShadow>        shadow;
};

/// <summary>
/// Validates that a normalized source crop rectangle has finite coordinates in [0, 1]
/// with positive dimensions and stays within 1.0 + 1e-6 on both axes.
/// </summary>
[[nodiscard]] bool is_valid_normalized_crop_rect(const NativeNormalizedCropRect &crop) noexcept;

/// <summary>
/// Clamps a validated normalized crop rectangle to [0, 1] and canonicalizes -0.0 to +0.0.
/// </summary>
[[nodiscard]] NativeNormalizedCropRect
normalize_crop_rect(const NativeNormalizedCropRect &crop) noexcept;

/// <summary>
/// Checks whether target photo dimensions preserve the effective cropped source aspect ratio
/// within 1px plus +/-0.5px integer rounding tolerance on the source proxy dimensions.
/// </summary>
[[nodiscard]] bool
preserves_cropped_aspect_ratio(double                                         source_width,
                               double                                         source_height,
                               const std::optional<NativeNormalizedCropRect> &source_crop,
                               double                                         target_width,
                               double                                         target_height) noexcept;

/// <summary>
/// A subpixel-capable final content rectangle. It is parsed only after
/// Managed Grid resolution, so it cannot carry template layout semantics.
/// </summary>
struct NativeContentPixelRect {
    double x;
    double y;
    double width;
    double height;
};

struct NativeLogoIntrinsicSize {
    double width_px;
    double height_px;
};

struct NativeLogoResource {
    std::string             resource_path;
    NativeLogoFormat        format;
    NativeLogoIntrinsicSize intrinsic_size;
};

/// <summary>
/// A resource already resolved by Managed's LogoRegistry. Native does not
/// discover logical IDs or alter intrinsic metadata; it only decodes/renders
/// this explicit file.
/// </summary>
struct NativeResolvedLogo {
    std::string                       asset_id;
    std::string                       resource_path;
    NativeLogoFormat                  format;
    NativeLogoIntrinsicSize           intrinsic_size;
    std::optional<NativeArgbColor>    tint_color;
    bool                              preserve_color = false;
    std::optional<NativeLogoResource> black_variant;
    std::optional<NativeLogoResource> white_variant;
    double                            opacity = 1.0;
};

struct NativeLogoInfoBarItem {
    std::string            id;
    NativeContentPixelRect bounds;
    NativeContentPixelRect clip_bounds;
    NativeResolvedLogo     logo;
};

struct NativeFontFace {
    std::string  font_path;
    std::int32_t font_face_index  = 0;
    bool         synthetic_italic = false;
    bool         synthetic_bold   = false;
};

struct NativeFontFallbacks {
    std::vector<NativeFontFace> chinese;
    std::vector<NativeFontFace> latin;
};

struct NativeTextInfoBarItem {
    std::string                        id;
    NativeContentPixelRect             bounds;
    NativeContentPixelRect             clip_bounds;
    std::string                        text;
    std::string                        font_path;
    NativeArgbColor                    color;
    double                             font_size_px;
    std::int32_t                       font_face_index  = 0;
    bool                               synthetic_italic = false;
    bool                               synthetic_bold = false;
    std::optional<NativeFontFallbacks> font_fallbacks;
};

struct NativeConnectorInfoBarItem {
    std::string                id;
    NativeContentPixelRect     bounds;
    NativeContentPixelRect     clip_bounds;
    NativeConnectorRenderKind  render_kind;
    NativeArgbColor            color;
    std::optional<std::string> symbol;
    std::optional<std::string> font_path;
    std::optional<double>      font_size_px;
    std::int32_t               font_face_index = 0;
};

struct NativeRectangleDecoration {
    double                         corner_radius_px = 0.0;
    double                         stroke_width_px  = 0.0;
    std::optional<NativeArgbColor> stroke_color;
};

struct NativeDividerInfoBarItem {
    std::string            id;
    NativeContentPixelRect bounds;
    NativeContentPixelRect clip_bounds;
    NativeArgbColor        color;
    // Presence selects subpixel rectangle coverage; absence retains legacy Divider rasterization.
    std::optional<NativeRectangleDecoration> decoration;
};

using NativeInfoBarItem = std::variant<NativeLogoInfoBarItem,
                                       NativeTextInfoBarItem,
                                       NativeConnectorInfoBarItem,
                                       NativeDividerInfoBarItem>;

struct NativeInfoBarPlan {
    std::string                    id;
    std::optional<NativeArgbColor> background_color;
    std::vector<NativeInfoBarItem> items;
};

/// <summary>
/// Preview-only viewport ROI specification (Contract v11). Rasterizes only output_size
/// pixels while keeping virtual canvas, rounded photo, and shadow geometry consistent with export.
/// </summary>
struct NativeRenderViewport {
    double                 virtual_canvas_width_px  = 0.0;
    double                 virtual_canvas_height_px = 0.0;
    NativeContentPixelRect photo_bounds_px{};
    double                 origin_x_px              = 0.0;
    double                 origin_y_px              = 0.0;
    PixelSize              output_size{};
};

struct NativeCompositionPlan {
    ResolvedLayout                      layout;
    std::vector<NativeInfoBarPlan>      info_bars;
    NativeBackgroundPlan                background;
    std::optional<NativePhotoPlan>      photo;
    std::optional<NativeRenderViewport> viewport;
};

struct NativeInputImage {
    std::string       path;
    NativeImageFormat format;
    NativePixelSize   pixel_size;
};

struct NativeOutputImage {
    std::string                 path;
    NativeImageFormat           format;
    std::optional<std::int32_t> jpeg_quality;
};

/// <summary>
/// An owned C++ representation of the versioned JSON request. No string or
/// collection in this structure borrows memory from RenderRequestEnvelope.
/// </summary>
struct NativeRenderRequest {
    std::uint32_t         contract_version;
    NativeInputImage      input;
    NativeOutputImage     output;
    NativeCompositionPlan composition;
};

enum class NativeRenderRequestParseErrorCode : std::uint32_t {
    None = 0,
    InvalidEnvelope,
    InvalidJson,
    InvalidRoot,
    MissingRequiredProperty,
    InvalidPropertyType,
    InvalidPropertyValue,
    UnsupportedEnumValue,
    UnsupportedItemType,
    UnsupportedContractVersion,
    ContractVersionMismatch,
    InvalidResolvedLayout,
};

struct NativeRenderRequestParseError {
    NativeRenderRequestParseErrorCode code = NativeRenderRequestParseErrorCode::None;
    std::string                       path;
    std::string                       message;
};

struct NativeRenderRequestParseResult {
    std::optional<NativeRenderRequest> request;
    NativeRenderRequestParseError      error;

    [[nodiscard]] bool succeeded() const noexcept
    {
        return request.has_value() && error.code == NativeRenderRequestParseErrorCode::None;
    }
};

/// <summary>
/// The result of parsing the composition-only payload accepted by preview
/// rendering. Unlike NativeRenderRequest, it deliberately has no input/output
/// file settings because preview input is supplied as borrowed pixels.
/// </summary>
struct NativePreviewCompositionParseResult {
    std::optional<NativeCompositionPlan> composition;
    NativeRenderRequestParseError        error;

    [[nodiscard]] bool succeeded() const noexcept
    {
        return composition.has_value() && error.code == NativeRenderRequestParseErrorCode::None;
    }
};

struct NativeTextMeasurementItemParseResult {
    std::optional<NativeTextInfoBarItem> item;
    NativeRenderRequestParseError        error;

    [[nodiscard]] bool succeeded() const noexcept
    {
        return item.has_value() && error.code == NativeRenderRequestParseErrorCode::None;
    }
};

/// Parses the same resolved text item used by preview and export rendering.
[[nodiscard]] NativeTextMeasurementItemParseResult
parse_native_text_measurement_item(std::string_view text_item_json_utf8);

/// <summary>
/// Validates the envelope, parses its UTF-8 JSON payload, and returns an owned
/// Native v8 or legacy v7 request. The payload contains final bounds, clip
/// bounds, and LogoRegistry-resolved Logo resources for every InfoBar item; Native never
/// resolves rows, columns, order, gap, template percentages, visual scales,
/// or logical asset IDs.
/// </summary>
[[nodiscard]] NativeRenderRequestParseResult
parse_native_render_request(const RenderRequestEnvelope &envelope);

/// <summary>
/// Parses a file-export payload whose contractVersion is carried in JSON only.
/// The envelope overload additionally checks an explicit transport version.
/// </summary>
[[nodiscard]] NativeRenderRequestParseResult
parse_native_render_request(std::string_view request_json_utf8);

/// <summary>
/// Parses a resolved composition JSON object for preview rendering. The optional
/// photo/tint fields opt into v8 behavior without a separate preview envelope. The
/// source size is provided by the borrowed pixel descriptor rather than a
/// file-based input section.
/// </summary>
[[nodiscard]] NativePreviewCompositionParseResult
parse_native_preview_composition(std::string_view composition_json_utf8,
                                 NativePixelSize  source_image_size);

} // namespace watermark::core
