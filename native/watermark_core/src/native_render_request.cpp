#include "watermark_core/native_render_request.h"

#include <algorithm>
#include <cmath>
#include <cstdint>
#include <filesystem>
#include <limits>
#include <string>
#include <string_view>
#include <unordered_set>
#include <utility>

#include <nlohmann/json.hpp>

namespace watermark::core {
namespace {

using Json = nlohmann::json;

class ParseContext {
public:
    bool fail(NativeRenderRequestParseErrorCode code, std::string path, std::string message)
    {
        if (_error.code == NativeRenderRequestParseErrorCode::None) {
            _error = NativeRenderRequestParseError{
                .code    = code,
                .path    = std::move(path),
                .message = std::move(message),
            };
        }

        return false;
    }

    [[nodiscard]] NativeRenderRequestParseResult failure() const
    {
        return NativeRenderRequestParseResult{
            .request = std::nullopt,
            .error   = _error,
        };
    }

    [[nodiscard]] NativePreviewCompositionParseResult preview_failure() const
    {
        return NativePreviewCompositionParseResult{
            .composition = std::nullopt,
            .error       = _error,
        };
    }

    [[nodiscard]] NativeTextMeasurementItemParseResult text_measurement_failure() const
    {
        return NativeTextMeasurementItemParseResult{
            .item  = std::nullopt,
            .error = _error,
        };
    }

private:
    NativeRenderRequestParseError _error;
};

[[nodiscard]] NativeRenderRequestParseResult
make_failure(NativeRenderRequestParseErrorCode code, std::string path, std::string message)
{
    return NativeRenderRequestParseResult{
        .request = std::nullopt,
        .error =
            NativeRenderRequestParseError{
                .code    = code,
                .path    = std::move(path),
                .message = std::move(message),
            },
    };
}

[[nodiscard]] NativePreviewCompositionParseResult
make_preview_failure(NativeRenderRequestParseErrorCode code, std::string path, std::string message)
{
    return NativePreviewCompositionParseResult{
        .composition = std::nullopt,
        .error =
            NativeRenderRequestParseError{
                .code    = code,
                .path    = std::move(path),
                .message = std::move(message),
            },
    };
}

[[nodiscard]] std::string property_path(const std::string &parent_path,
                                        std::string_view   property_name)
{
    return parent_path + "." + std::string(property_name);
}

[[nodiscard]] std::string index_path(const std::string &parent_path, std::size_t index)
{
    return parent_path + "[" + std::to_string(index) + "]";
}

[[nodiscard]] bool ensure_object(const Json &value, const std::string &path, ParseContext &context)
{
    if (value.is_object()) {
        return true;
    }

    return context.fail(
        NativeRenderRequestParseErrorCode::InvalidPropertyType, path, "Expected a JSON object.");
}

[[nodiscard]] const Json *required_member(const Json        &object,
                                          std::string_view   member_name,
                                          const std::string &object_path,
                                          ParseContext      &context)
{
    if (!ensure_object(object, object_path, context)) {
        return nullptr;
    }

    const auto member = object.find(std::string(member_name));
    if (member == object.end() || member->is_null()) {
        context.fail(NativeRenderRequestParseErrorCode::MissingRequiredProperty,
                     property_path(object_path, member_name),
                     "A required property is missing or null.");
        return nullptr;
    }

    return &member.value();
}

[[nodiscard]] const Json *optional_member(const Json &object, std::string_view member_name)
{
    const auto member = object.find(std::string(member_name));
    if (member == object.end() || member->is_null()) {
        return nullptr;
    }

    return &member.value();
}

[[nodiscard]] bool parse_optional_bool_member(const Json        &value,
                                              std::string_view   name,
                                              const std::string &path,
                                              ParseContext      &context,
                                              bool              &result)
{
    const auto member = value.find(std::string(name));
    if (member == value.end()) {
        return true;
    }
    if (!member->is_boolean()) {
        return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyType,
                            property_path(path, name),
                            "Expected a Boolean.");
    }
    result = member->get<bool>();
    return true;
}

[[nodiscard]] bool parse_int32(const Json        &value,
                               const std::string &path,
                               ParseContext      &context,
                               std::int32_t      &parsed_value)
{
    if (value.is_number_integer()) {
        const auto candidate = value.get<std::int64_t>();
        if (candidate < std::numeric_limits<std::int32_t>::min()
            || candidate > std::numeric_limits<std::int32_t>::max()) {
            return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                                path,
                                "The integer value is outside the supported 32-bit range.");
        }

        parsed_value = static_cast<std::int32_t>(candidate);
        return true;
    }

    if (value.is_number_unsigned()) {
        const auto candidate = value.get<std::uint64_t>();
        if (candidate > static_cast<std::uint64_t>(std::numeric_limits<std::int32_t>::max())) {
            return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                                path,
                                "The integer value is outside the supported 32-bit range.");
        }

        parsed_value = static_cast<std::int32_t>(candidate);
        return true;
    }

    return context.fail(
        NativeRenderRequestParseErrorCode::InvalidPropertyType, path, "Expected an integer.");
}

[[nodiscard]] bool parse_nonnegative_int32(const Json        &value,
                                           const std::string &path,
                                           ParseContext      &context,
                                           std::int32_t      &parsed_value)
{
    if (!parse_int32(value, path, context, parsed_value)) {
        return false;
    }

    if (parsed_value >= 0) {
        return true;
    }

    return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                        path,
                        "Expected zero or a positive integer.");
}

[[nodiscard]] bool parse_uint32(const Json        &value,
                                const std::string &path,
                                ParseContext      &context,
                                std::uint32_t     &parsed_value)
{
    if (value.is_number_integer()) {
        const auto candidate = value.get<std::int64_t>();
        if (candidate < 0
            || static_cast<std::uint64_t>(candidate) > std::numeric_limits<std::uint32_t>::max()) {
            return context.fail(
                NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                path,
                "The integer value is outside the supported unsigned 32-bit range.");
        }

        parsed_value = static_cast<std::uint32_t>(candidate);
        return true;
    }

    if (value.is_number_unsigned()) {
        const auto candidate = value.get<std::uint64_t>();
        if (candidate > std::numeric_limits<std::uint32_t>::max()) {
            return context.fail(
                NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                path,
                "The integer value is outside the supported unsigned 32-bit range.");
        }

        parsed_value = static_cast<std::uint32_t>(candidate);
        return true;
    }

    return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyType,
                        path,
                        "Expected an unsigned integer.");
}

[[nodiscard]] bool parse_positive_int32(const Json        &value,
                                        const std::string &path,
                                        ParseContext      &context,
                                        std::int32_t      &parsed_value)
{
    if (!parse_int32(value, path, context, parsed_value)) {
        return false;
    }

    if (parsed_value > 0) {
        return true;
    }

    return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                        path,
                        "Expected a positive integer.");
}

[[nodiscard]] bool parse_number(const Json        &value,
                                const std::string &path,
                                ParseContext      &context,
                                double            &parsed_value)
{
    if (!value.is_number()) {
        return context.fail(
            NativeRenderRequestParseErrorCode::InvalidPropertyType, path, "Expected a number.");
    }

    parsed_value = value.get<double>();
    if (std::isfinite(parsed_value)) {
        return true;
    }

    return context.fail(
        NativeRenderRequestParseErrorCode::InvalidPropertyValue, path, "Expected a finite number.");
}

[[nodiscard]] bool parse_string(const Json        &value,
                                const std::string &path,
                                ParseContext      &context,
                                std::string       &parsed_value)
{
    if (!value.is_string()) {
        return context.fail(
            NativeRenderRequestParseErrorCode::InvalidPropertyType, path, "Expected a string.");
    }

    parsed_value = value.get<std::string>();
    return true;
}

[[nodiscard]] bool has_visible_character(const std::string &value)
{
    for (const unsigned char character : value) {
        if (character > 0x20U) {
            return true;
        }
    }

    return false;
}

[[nodiscard]] bool is_valid_glyph_connector_text(std::string_view symbol) noexcept
{
    if (symbol.empty() || symbol.size() > 48U) {
        return false;
    }

    for (const unsigned char character : symbol) {
        if (character < 0x20U || character == 0x7FU) {
            return false;
        }
    }
    return true;
}

[[nodiscard]] bool parse_nonblank_string(const Json        &value,
                                         const std::string &path,
                                         ParseContext      &context,
                                         std::string       &parsed_value)
{
    if (!parse_string(value, path, context, parsed_value)) {
        return false;
    }

    if (has_visible_character(parsed_value)) {
        return true;
    }

    return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                        path,
                        "Expected a non-blank string.");
}

[[nodiscard]] int decode_hex_digit(char character) noexcept
{
    if (character >= '0' && character <= '9') {
        return character - '0';
    }

    if (character >= 'a' && character <= 'f') {
        return character - 'a' + 10;
    }

    if (character >= 'A' && character <= 'F') {
        return character - 'A' + 10;
    }

    return -1;
}

[[nodiscard]] bool parse_argb_color(const Json        &value,
                                    const std::string &path,
                                    ParseContext      &context,
                                    NativeArgbColor   &parsed_color)
{
    std::string encoded_color;
    if (!parse_string(value, path, context, encoded_color)) {
        return false;
    }

    if (encoded_color.size() != 9 || encoded_color.front() != '#') {
        return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                            path,
                            "An ARGB color must use the #AARRGGBB format.");
    }

    std::uint8_t channels[4]{};
    for (std::size_t index = 0; index < 4; ++index) {
        const auto high = decode_hex_digit(encoded_color[1 + (index * 2)]);
        const auto low  = decode_hex_digit(encoded_color[2 + (index * 2)]);
        if (high < 0 || low < 0) {
            return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                                path,
                                "An ARGB color must contain eight hexadecimal digits.");
        }

        channels[index] = static_cast<std::uint8_t>((high << 4) | low);
    }

    parsed_color = NativeArgbColor{
        .alpha = channels[0],
        .red   = channels[1],
        .green = channels[2],
        .blue  = channels[3],
    };
    return true;
}

[[nodiscard]] bool parse_optional_color_member(const Json                     &object,
                                               std::string_view                member_name,
                                               const std::string              &object_path,
                                               ParseContext                   &context,
                                               std::optional<NativeArgbColor> &parsed_color)
{
    parsed_color.reset();
    const Json *value = optional_member(object, member_name);
    if (value == nullptr) {
        return true;
    }

    NativeArgbColor color{};
    if (!parse_argb_color(*value, property_path(object_path, member_name), context, color)) {
        return false;
    }

    parsed_color = color;
    return true;
}

[[nodiscard]] std::optional<NativeImageFormat>
parse_image_format(const Json &value, const std::string &path, ParseContext &context)
{
    std::string encoded_format;
    if (!parse_string(value, path, context, encoded_format)) {
        return std::nullopt;
    }

    if (encoded_format == "jpeg") {
        return NativeImageFormat::Jpeg;
    }

    if (encoded_format == "png") {
        return NativeImageFormat::Png;
    }

    context.fail(
        NativeRenderRequestParseErrorCode::UnsupportedEnumValue,
        path,
        "Only the jpeg and png image formats are supported by the native render contract.");
    return std::nullopt;
}

[[nodiscard]] std::optional<NativeLogoFormat>
parse_logo_format(const Json &value, const std::string &path, ParseContext &context)
{
    std::string encoded_format;
    if (!parse_string(value, path, context, encoded_format)) {
        return std::nullopt;
    }

    if (encoded_format == "png") {
        return NativeLogoFormat::Png;
    }

    if (encoded_format == "svg") {
        return NativeLogoFormat::Svg;
    }

    if (encoded_format == "jpeg") {
        return NativeLogoFormat::Jpeg;
    }

    context.fail(
        NativeRenderRequestParseErrorCode::UnsupportedEnumValue, path, "Unsupported Logo format.");
    return std::nullopt;
}

[[nodiscard]] std::optional<FrameSideType>
parse_frame_side_type(const Json &value, const std::string &path, ParseContext &context)
{
    std::string encoded_type;
    if (!parse_string(value, path, context, encoded_type)) {
        return std::nullopt;
    }

    if (encoded_type == "border") {
        return FrameSideType::Border;
    }

    if (encoded_type == "infoBar") {
        return FrameSideType::InfoBar;
    }

    if (encoded_type == "none") {
        return FrameSideType::None;
    }

    context.fail(NativeRenderRequestParseErrorCode::UnsupportedEnumValue,
                 path,
                 "Unsupported frame side type.");
    return std::nullopt;
}

[[nodiscard]] std::optional<NativeBackgroundMode>
parse_background_mode(const Json &value, const std::string &path, ParseContext &context)
{
    std::string encoded_mode;
    if (!parse_string(value, path, context, encoded_mode)) {
        return std::nullopt;
    }

    if (encoded_mode == "solid") {
        return NativeBackgroundMode::Solid;
    }

    if (encoded_mode == "image") {
        return NativeBackgroundMode::Image;
    }

    context.fail(NativeRenderRequestParseErrorCode::UnsupportedEnumValue,
                 path,
                 "Unsupported Background mode.");
    return std::nullopt;
}

[[nodiscard]] std::optional<NativeBackgroundPlan>
parse_background_plan(const Json &value, const std::string &path, ParseContext &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *mode_value = required_member(value, "mode", path, context);
    const Json *blur_value = required_member(value, "blurIntensity", path, context);
    if (mode_value == nullptr || blur_value == nullptr) {
        return std::nullopt;
    }

    const auto mode = parse_background_mode(*mode_value, property_path(path, "mode"), context);
    NativeBackgroundPlan plan;
    if (!parse_number(
            *blur_value, property_path(path, "blurIntensity"), context, plan.blur_intensity)
        || !mode.has_value()) {
        return std::nullopt;
    }

    if (plan.blur_intensity < 0.0 || plan.blur_intensity > 1.0) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     property_path(path, "blurIntensity"),
                     "Background blurIntensity must be a normalized value between 0 and 1.");
        return std::nullopt;
    }

    plan.mode = *mode;
    if (!parse_optional_color_member(value, "solidColor", path, context, plan.solid_color)) {
        return std::nullopt;
    }
    if (plan.solid_color.has_value()
        && (plan.mode != NativeBackgroundMode::Solid || plan.solid_color->alpha != 255)) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     property_path(path, "solidColor"),
                     "A solid background color must be opaque and use solid mode.");
        return std::nullopt;
    }
    return plan;
}

[[nodiscard]] std::optional<NativePixelSize>
parse_pixel_size(const Json &value, const std::string &path, ParseContext &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *width_value  = required_member(value, "width", path, context);
    const Json *height_value = required_member(value, "height", path, context);
    if (width_value == nullptr || height_value == nullptr) {
        return std::nullopt;
    }

    std::int32_t width  = 0;
    std::int32_t height = 0;
    if (!parse_positive_int32(*width_value, property_path(path, "width"), context, width)
        || !parse_positive_int32(*height_value, property_path(path, "height"), context, height)) {
        return std::nullopt;
    }

    return NativePixelSize{
        .width  = width,
        .height = height,
    };
}

[[nodiscard]] std::optional<NativeLogoIntrinsicSize>
parse_logo_intrinsic_size(const Json &value, const std::string &path, ParseContext &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *width_value  = required_member(value, "widthPx", path, context);
    const Json *height_value = required_member(value, "heightPx", path, context);
    if (width_value == nullptr || height_value == nullptr) {
        return std::nullopt;
    }

    NativeLogoIntrinsicSize size{};
    if (!parse_number(*width_value, property_path(path, "widthPx"), context, size.width_px)
        || !parse_number(*height_value, property_path(path, "heightPx"), context, size.height_px)) {
        return std::nullopt;
    }

    if (size.width_px <= 0.0 || size.height_px <= 0.0) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     path,
                     "Logo intrinsic size must contain positive finite dimensions.");
        return std::nullopt;
    }

    return size;
}

[[nodiscard]] std::optional<NativeLogoResource>
parse_logo_resource(const Json &value, const std::string &path, ParseContext &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }
    const auto *resource_path_value  = required_member(value, "resourcePath", path, context);
    const auto *format_value         = required_member(value, "format", path, context);
    const auto *intrinsic_size_value = required_member(value, "intrinsicSize", path, context);
    if (resource_path_value == nullptr || format_value == nullptr
        || intrinsic_size_value == nullptr) {
        return std::nullopt;
    }
    NativeLogoResource resource{};
    if (!parse_nonblank_string(*resource_path_value,
                               property_path(path, "resourcePath"),
                               context,
                               resource.resource_path)) {
        return std::nullopt;
    }
    if (!std::filesystem::path(resource.resource_path).is_absolute()) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     property_path(path, "resourcePath"),
                     "Logo resourcePath must be an absolute path resolved by Managed.");
        return std::nullopt;
    }
    const auto format = parse_logo_format(*format_value, property_path(path, "format"), context);
    const auto size   = parse_logo_intrinsic_size(
        *intrinsic_size_value, property_path(path, "intrinsicSize"), context);
    if (!format.has_value() || !size.has_value()) {
        return std::nullopt;
    }
    resource.format         = *format;
    resource.intrinsic_size = *size;
    return resource;
}

[[nodiscard]] std::optional<NativeResolvedLogo>
parse_resolved_logo(const Json &value, const std::string &path, ParseContext &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *asset_id_value       = required_member(value, "assetId", path, context);
    const Json *resource_path_value  = required_member(value, "resourcePath", path, context);
    const Json *format_value         = required_member(value, "format", path, context);
    const Json *intrinsic_size_value = required_member(value, "intrinsicSize", path, context);
    if (asset_id_value == nullptr || resource_path_value == nullptr || format_value == nullptr
        || intrinsic_size_value == nullptr) {
        return std::nullopt;
    }

    NativeResolvedLogo logo{};
    if (!parse_nonblank_string(
            *asset_id_value, property_path(path, "assetId"), context, logo.asset_id)
        || !parse_nonblank_string(*resource_path_value,
                                  property_path(path, "resourcePath"),
                                  context,
                                  logo.resource_path)) {
        return std::nullopt;
    }

    if (logo.asset_id.find('/') != std::string::npos
        || logo.asset_id.find('\\') != std::string::npos) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     property_path(path, "assetId"),
                     "Logo assetId must be a logical identifier, not a file path.");
        return std::nullopt;
    }

    if (!std::filesystem::path(logo.resource_path).is_absolute()) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     property_path(path, "resourcePath"),
                     "Logo resourcePath must be an absolute path resolved by Managed.");
        return std::nullopt;
    }

    const auto format = parse_logo_format(*format_value, property_path(path, "format"), context);
    const auto intrinsic_size = parse_logo_intrinsic_size(
        *intrinsic_size_value, property_path(path, "intrinsicSize"), context);
    if (!format.has_value() || !intrinsic_size.has_value()) {
        return std::nullopt;
    }

    logo.format         = *format;
    logo.intrinsic_size = *intrinsic_size;
    if (const auto opacity = value.find("opacity"); opacity != value.end()) {
        if (!parse_number(*opacity, property_path(path, "opacity"), context, logo.opacity)) {
            return std::nullopt;
        }
        if (logo.opacity < 0.0 || logo.opacity > 1.0) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                         property_path(path, "opacity"),
                         "Graphic opacity must be in 0..1.");
            return std::nullopt;
        }
    }
    if (!parse_optional_color_member(value, "tintColor", path, context, logo.tint_color)) {
        return std::nullopt;
    }
    if (!parse_optional_bool_member(value, "preserveColor", path, context, logo.preserve_color)) {
        return std::nullopt;
    }
    for (const auto name : {"blackVariant", "whiteVariant"}) {
        if (const auto *variant = optional_member(value, name); variant != nullptr) {
            auto resource = parse_logo_resource(*variant, property_path(path, name), context);
            if (!resource.has_value()) {
                return std::nullopt;
            }
            (std::string_view(name) == "blackVariant" ? logo.black_variant : logo.white_variant) =
                std::move(resource);
        }
    }
    return logo;
}

struct ParsedInfoBarItemGeometry {
    std::string            id;
    NativeContentPixelRect bounds;
    NativeContentPixelRect clip_bounds;
};

[[nodiscard]] std::optional<NativeContentPixelRect>
parse_content_pixel_rect(const Json &value, const std::string &path, ParseContext &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *x_value      = required_member(value, "x", path, context);
    const Json *y_value      = required_member(value, "y", path, context);
    const Json *width_value  = required_member(value, "width", path, context);
    const Json *height_value = required_member(value, "height", path, context);
    if (x_value == nullptr || y_value == nullptr || width_value == nullptr
        || height_value == nullptr) {
        return std::nullopt;
    }

    NativeContentPixelRect result{};
    if (!parse_number(*x_value, property_path(path, "x"), context, result.x)
        || !parse_number(*y_value, property_path(path, "y"), context, result.y)
        || !parse_number(*width_value, property_path(path, "width"), context, result.width)
        || !parse_number(*height_value, property_path(path, "height"), context, result.height)) {
        return std::nullopt;
    }

    if (result.width <= 0.0 || result.height <= 0.0 || !std::isfinite(result.x + result.width)
        || !std::isfinite(result.y + result.height)) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     path,
                     "Final content bounds require finite origin and positive finite dimensions.");
        return std::nullopt;
    }

    return result;
}

[[nodiscard]] std::optional<ParsedInfoBarItemGeometry>
parse_info_bar_item_geometry(const Json &value, const std::string &path, ParseContext &context)
{
    const Json *id_value          = required_member(value, "id", path, context);
    const Json *bounds_value      = required_member(value, "bounds", path, context);
    const Json *clip_bounds_value = required_member(value, "clipBounds", path, context);
    if (id_value == nullptr || bounds_value == nullptr || clip_bounds_value == nullptr) {
        return std::nullopt;
    }

    ParsedInfoBarItemGeometry result{};
    if (!parse_nonblank_string(*id_value, property_path(path, "id"), context, result.id)) {
        return std::nullopt;
    }

    const auto bounds =
        parse_content_pixel_rect(*bounds_value, property_path(path, "bounds"), context);
    const auto clip_bounds =
        parse_content_pixel_rect(*clip_bounds_value, property_path(path, "clipBounds"), context);
    if (!bounds.has_value() || !clip_bounds.has_value()) {
        return std::nullopt;
    }

    result.bounds      = *bounds;
    result.clip_bounds = *clip_bounds;
    return result;
}

[[nodiscard]] std::optional<NativeConnectorRenderKind>
parse_connector_render_kind(const Json &value, const std::string &path, ParseContext &context)
{
    std::string encoded_kind;
    if (!parse_string(value, path, context, encoded_kind)) {
        return std::nullopt;
    }

    if (encoded_kind == "primitiveVerticalLine") {
        return NativeConnectorRenderKind::PrimitiveVerticalLine;
    }

    if (encoded_kind == "glyph") {
        return NativeConnectorRenderKind::Glyph;
    }

    context.fail(NativeRenderRequestParseErrorCode::UnsupportedEnumValue,
                 path,
                 "Unsupported Connector render kind.");
    return std::nullopt;
}

[[nodiscard]] std::optional<NativeInfoBarItem>
parse_logo_info_bar_item(const Json               &value,
                         const std::string        &path,
                         ParsedInfoBarItemGeometry geometry,
                         ParseContext             &context)
{
    const Json *logo_value = required_member(value, "logo", path, context);
    if (logo_value == nullptr) {
        return std::nullopt;
    }

    auto logo = parse_resolved_logo(*logo_value, property_path(path, "logo"), context);
    if (!logo.has_value()) {
        return std::nullopt;
    }

    return NativeInfoBarItem(NativeLogoInfoBarItem{
        .id          = std::move(geometry.id),
        .bounds      = geometry.bounds,
        .clip_bounds = geometry.clip_bounds,
        .logo        = std::move(*logo),
    });
}

[[nodiscard]] std::optional<NativeInfoBarItem>
parse_divider_info_bar_item(const Json               &value,
                            const std::string        &path,
                            ParsedInfoBarItemGeometry geometry,
                            ParseContext             &context)
{
    const Json *color_value = required_member(value, "color", path, context);
    if (color_value == nullptr) {
        return std::nullopt;
    }

    NativeArgbColor color{};
    if (!parse_argb_color(*color_value, property_path(path, "color"), context, color)) {
        return std::nullopt;
    }

    std::optional<NativeRectangleDecoration> decoration;
    if (const auto *encoded = optional_member(value, "decoration"); encoded != nullptr) {
        const auto decoration_path = property_path(path, "decoration");
        if (!ensure_object(*encoded, decoration_path, context)) {
            return std::nullopt;
        }
        decoration.emplace();
        for (const auto &field : {std::pair{"cornerRadiusPx", &decoration->corner_radius_px},
                                  std::pair{"strokeWidthPx", &decoration->stroke_width_px}}) {
            if (const auto *number = optional_member(*encoded, field.first); number != nullptr) {
                const auto field_path = property_path(decoration_path, field.first);
                if (!parse_number(*number, field_path, context, *field.second)) {
                    return std::nullopt;
                }
                if (*field.second < 0.0) {
                    context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                                 field_path,
                                 "Rectangle radius and inner stroke width must be non-negative.");
                    return std::nullopt;
                }
            }
        }
        if (const auto *stroke = optional_member(*encoded, "strokeColor"); stroke != nullptr) {
            NativeArgbColor stroke_color{};
            if (!parse_argb_color(*stroke,
                                  property_path(decoration_path, "strokeColor"),
                                  context,
                                  stroke_color)) {
                return std::nullopt;
            }
            decoration->stroke_color = stroke_color;
        }
        if (decoration->stroke_width_px > 0.0 && !decoration->stroke_color.has_value()) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                         property_path(decoration_path, "strokeColor"),
                         "An inner stroke requires a color.");
            return std::nullopt;
        }
    }

    return NativeInfoBarItem(NativeDividerInfoBarItem{
        .id          = std::move(geometry.id),
        .bounds      = geometry.bounds,
        .clip_bounds = geometry.clip_bounds,
        .color       = color,
        .decoration  = decoration,
    });
}

[[nodiscard]] bool parse_final_text_fields(const Json        &value,
                                           const std::string &path,
                                           ParseContext      &context,
                                           std::string       &text,
                                           std::string       &font_path,
                                           NativeArgbColor   &color,
                                           double            &font_size_px,
                                           std::int32_t      &font_face_index,
                                           bool              &synthetic_italic,
                                           bool              &synthetic_bold,
                                           bool               allow_blank_text = false)
{
    const Json *text_value      = required_member(value, "text", path, context);
    const Json *font_path_value = required_member(value, "fontPath", path, context);
    const Json *color_value     = required_member(value, "color", path, context);
    const Json *font_size_value = required_member(value, "fontSizePx", path, context);
    if (text_value == nullptr || font_path_value == nullptr || color_value == nullptr
        || font_size_value == nullptr) {
        return false;
    }

    if (!(allow_blank_text
              ? parse_string(*text_value, property_path(path, "text"), context, text)
              : parse_nonblank_string(*text_value, property_path(path, "text"), context, text))
        || !parse_nonblank_string(
            *font_path_value, property_path(path, "fontPath"), context, font_path)
        || !parse_argb_color(*color_value, property_path(path, "color"), context, color)
        || !parse_number(
            *font_size_value, property_path(path, "fontSizePx"), context, font_size_px)) {
        return false;
    }

    if (text.empty()) {
        return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                            property_path(path, "text"),
                            "A text measurement item requires non-empty text.");
    }

    if (text.find('\r') != std::string::npos || text.find('\n') != std::string::npos) {
        return context.fail(
            NativeRenderRequestParseErrorCode::InvalidPropertyValue,
            property_path(path, "text"),
            "A text item must contain one logical line and cannot contain CR or LF characters.");
    }

    if (font_size_px <= 0.0) {
        return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                            property_path(path, "fontSizePx"),
                            "A text item requires a positive finite fontSizePx.");
    }

    const Json *face_index_value =
        value.contains("fontFaceIndex") ? &value.at("fontFaceIndex") : nullptr;
    if (face_index_value != nullptr
        && !parse_nonnegative_int32(
            *face_index_value, property_path(path, "fontFaceIndex"), context, font_face_index)) {
        return false;
    }

    if (value.contains("syntheticItalic")) {
        const auto &italic_value = value.at("syntheticItalic");
        if (!italic_value.is_boolean()) {
            return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyType,
                                property_path(path, "syntheticItalic"),
                                "syntheticItalic must be a Boolean.");
        }
        synthetic_italic = italic_value.get<bool>();
    }
    if (value.contains("syntheticBold")) {
        const auto &bold_value = value.at("syntheticBold");
        if (!bold_value.is_boolean()) {
            return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyType,
                                property_path(path, "syntheticBold"),
                                "syntheticBold must be a Boolean.");
        }
        synthetic_bold = bold_value.get<bool>();
    }

    return true;
}

[[nodiscard]] bool parse_font_fallback_queue(const Json                  &value,
                                             const std::string           &path,
                                             ParseContext                &context,
                                             std::vector<NativeFontFace> &queue)
{
    if (!value.is_array()) {
        return context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyType,
                            path,
                            "Expected an ordered array of resolved fallback font faces.");
    }
    queue.reserve(value.size());
    for (std::size_t index = 0; index < value.size(); ++index) {
        const auto    &entry           = value[index];
        const auto     entry_path      = index_path(path, index);
        const auto    *font_path_value = required_member(entry, "fontPath", entry_path, context);
        NativeFontFace face;
        if (font_path_value == nullptr
            || !parse_nonblank_string(
                *font_path_value, property_path(entry_path, "fontPath"), context, face.font_path)
            || !parse_optional_bool_member(
                entry, "syntheticItalic", entry_path, context, face.synthetic_italic)
            || !parse_optional_bool_member(
                entry, "syntheticBold", entry_path, context, face.synthetic_bold)) {
            return false;
        }
        if (entry.contains("fontFaceIndex")
            && !parse_nonnegative_int32(entry.at("fontFaceIndex"),
                                        property_path(entry_path, "fontFaceIndex"),
                                        context,
                                        face.font_face_index)) {
            return false;
        }
        queue.push_back(std::move(face));
    }
    return true;
}

[[nodiscard]] bool parse_font_fallbacks(const Json                         &value,
                                        const std::string                  &path,
                                        ParseContext                       &context,
                                        std::optional<NativeFontFallbacks> &fallbacks)
{
    if (!value.contains("fontFallbacks")) {
        return true;
    }
    const auto  fallback_path  = property_path(path, "fontFallbacks");
    const auto &fallback_value = value.at("fontFallbacks");
    const auto *chinese        = required_member(fallback_value, "chinese", fallback_path, context);
    const auto *latin          = required_member(fallback_value, "latin", fallback_path, context);
    NativeFontFallbacks parsed;
    if (chinese == nullptr || latin == nullptr
        || !parse_font_fallback_queue(
            *chinese, property_path(fallback_path, "chinese"), context, parsed.chinese)
        || !parse_font_fallback_queue(
            *latin, property_path(fallback_path, "latin"), context, parsed.latin)) {
        return false;
    }
    fallbacks = std::move(parsed);
    return true;
}

[[nodiscard]] std::optional<NativeInfoBarItem>
parse_text_info_bar_item(const Json               &value,
                         const std::string        &path,
                         ParsedInfoBarItemGeometry geometry,
                         ParseContext             &context,
                         bool                      allow_blank_text = false)
{
    std::string                        text;
    std::string                        font_path;
    NativeArgbColor                    color{};
    double                             font_size_px     = 0.0;
    std::int32_t                       font_face_index  = 0;
    bool                               synthetic_italic = false;
    bool                               synthetic_bold = false;
    std::optional<NativeFontFallbacks> font_fallbacks;
    if (!parse_final_text_fields(value,
                                 path,
                                 context,
                                 text,
                                 font_path,
                                 color,
                                 font_size_px,
                                 font_face_index,
                                 synthetic_italic,
                                 synthetic_bold,
                                 allow_blank_text)
        || !parse_font_fallbacks(value, path, context, font_fallbacks)) {
        return std::nullopt;
    }

    return NativeInfoBarItem(NativeTextInfoBarItem{
        .id               = std::move(geometry.id),
        .bounds           = geometry.bounds,
        .clip_bounds      = geometry.clip_bounds,
        .text             = std::move(text),
        .font_path        = std::move(font_path),
        .color            = color,
        .font_size_px     = font_size_px,
        .font_face_index  = font_face_index,
        .synthetic_italic = synthetic_italic,
        .synthetic_bold   = synthetic_bold,
        .font_fallbacks   = std::move(font_fallbacks),
    });
}

[[nodiscard]] std::optional<NativeInfoBarItem>
parse_connector_info_bar_item(const Json               &value,
                              const std::string        &path,
                              ParsedInfoBarItemGeometry geometry,
                              ParseContext             &context)
{
    const Json *render_kind_value = required_member(value, "renderKind", path, context);
    const Json *color_value       = required_member(value, "color", path, context);
    if (render_kind_value == nullptr || color_value == nullptr) {
        return std::nullopt;
    }

    const auto render_kind =
        parse_connector_render_kind(*render_kind_value, property_path(path, "renderKind"), context);
    NativeArgbColor color{};
    if (!render_kind.has_value()
        || !parse_argb_color(*color_value, property_path(path, "color"), context, color)) {
        return std::nullopt;
    }

    const Json *symbol_value    = optional_member(value, "symbol");
    const Json *font_path_value = optional_member(value, "fontPath");
    const Json *font_size_value = optional_member(value, "fontSizePx");
    const Json *face_index_value =
        value.contains("fontFaceIndex") ? &value.at("fontFaceIndex") : nullptr;
    if (*render_kind == NativeConnectorRenderKind::PrimitiveVerticalLine) {
        if (symbol_value != nullptr || font_path_value != nullptr || font_size_value != nullptr
            || face_index_value != nullptr) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                         path,
                         "Primitive Connector must not declare glyph text fields.");
            return std::nullopt;
        }

        return NativeInfoBarItem(NativeConnectorInfoBarItem{
            .id          = std::move(geometry.id),
            .bounds      = geometry.bounds,
            .clip_bounds = geometry.clip_bounds,
            .render_kind = *render_kind,
            .color       = color,
        });
    }

    if (symbol_value == nullptr || font_path_value == nullptr || font_size_value == nullptr) {
        context.fail(NativeRenderRequestParseErrorCode::MissingRequiredProperty,
                     path,
                     "Glyph Connector requires symbol, fontPath, and fontSizePx.");
        return std::nullopt;
    }

    std::string  symbol;
    std::string  font_path;
    double       font_size_px    = 0.0;
    std::int32_t font_face_index = 0;
    if (!parse_string(*symbol_value, property_path(path, "symbol"), context, symbol)
        || !parse_nonblank_string(
            *font_path_value, property_path(path, "fontPath"), context, font_path)
        || !parse_number(*font_size_value, property_path(path, "fontSizePx"), context, font_size_px)
        || (face_index_value != nullptr
            && !parse_nonnegative_int32(*face_index_value,
                                        property_path(path, "fontFaceIndex"),
                                        context,
                                        font_face_index))) {
        return std::nullopt;
    }

    if (symbol.find('\r') != std::string::npos || symbol.find('\n') != std::string::npos
        || font_size_px <= 0.0) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     path,
                     "Glyph Connector requires one final line of text and a positive fontSizePx.");
        return std::nullopt;
    }

    if (!is_valid_glyph_connector_text(symbol)) {
        context.fail(
            NativeRenderRequestParseErrorCode::InvalidPropertyValue,
            property_path(path, "symbol"),
            "Glyph Connector text must be a non-empty single line of at most 48 UTF-8 bytes.");
        return std::nullopt;
    }

    return NativeInfoBarItem(NativeConnectorInfoBarItem{
        .id              = std::move(geometry.id),
        .bounds          = geometry.bounds,
        .clip_bounds     = geometry.clip_bounds,
        .render_kind     = *render_kind,
        .color           = color,
        .symbol          = std::move(symbol),
        .font_path       = std::move(font_path),
        .font_size_px    = font_size_px,
        .font_face_index = font_face_index,
    });
}

[[nodiscard]] std::optional<NativeInfoBarItem> parse_info_bar_item(const Json        &value,
                                                                   const std::string &path,
                                                                   ParseContext      &context,
                                                                   bool allow_blank_text = false)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    for (const auto forbidden_field : {"order", "row", "rowSpan", "column", "itemGapPx"}) {
        if (optional_member(value, forbidden_field) != nullptr) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                         property_path(path, forbidden_field),
                         "Native Contract v7 does not accept Managed InfoBar Grid fields.");
            return std::nullopt;
        }
    }

    const Json *type_value = required_member(value, "type", path, context);
    if (type_value == nullptr) {
        return std::nullopt;
    }

    std::string item_type;
    if (!parse_string(*type_value, property_path(path, "type"), context, item_type)) {
        return std::nullopt;
    }

    const auto geometry = parse_info_bar_item_geometry(value, path, context);
    if (!geometry.has_value()) {
        return std::nullopt;
    }

    if (item_type == "logo") {
        return parse_logo_info_bar_item(value, path, *geometry, context);
    }

    if (item_type == "text") {
        return parse_text_info_bar_item(value, path, *geometry, context, allow_blank_text);
    }

    if (item_type == "connector") {
        return parse_connector_info_bar_item(value, path, *geometry, context);
    }

    if (item_type == "divider") {
        return parse_divider_info_bar_item(value, path, *geometry, context);
    }

    context.fail(NativeRenderRequestParseErrorCode::UnsupportedItemType,
                 property_path(path, "type"),
                 "Unsupported information-bar item type.");
    return std::nullopt;
}

[[nodiscard]] const std::string &item_id_of(const NativeInfoBarItem &item)
{
    return std::visit([](const auto &candidate) -> const std::string & { return candidate.id; },
                      item);
}

[[nodiscard]] std::optional<NativeInfoBarPlan>
parse_info_bar_plan(const Json &value, const std::string &path, ParseContext &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    if (optional_member(value, "itemGapPx") != nullptr) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     property_path(path, "itemGapPx"),
                     "Native Contract v7 does not accept Managed InfoBar Grid gap fields.");
        return std::nullopt;
    }

    const Json *id_value    = required_member(value, "id", path, context);
    const Json *items_value = required_member(value, "items", path, context);
    if (id_value == nullptr || items_value == nullptr) {
        return std::nullopt;
    }

    std::string id;
    if (!parse_nonblank_string(*id_value, property_path(path, "id"), context, id)) {
        return std::nullopt;
    }

    std::optional<NativeArgbColor> background_color;
    if (!parse_optional_color_member(value, "backgroundColor", path, context, background_color)) {
        return std::nullopt;
    }

    if (!items_value->is_array()) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyType,
                     property_path(path, "items"),
                     "Expected an array of information-bar items.");
        return std::nullopt;
    }

    std::vector<NativeInfoBarItem> items;
    items.reserve(items_value->size());
    std::unordered_set<std::string> item_ids;
    const auto                      items_path = property_path(path, "items");
    for (std::size_t index = 0; index < items_value->size(); ++index) {
        const auto item_path = index_path(items_path, index);
        auto       item      = parse_info_bar_item((*items_value)[index], item_path, context);
        if (!item.has_value()) {
            return std::nullopt;
        }

        if (!item_ids.insert(item_id_of(*item)).second) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                         property_path(item_path, "id"),
                         "Information-bar item IDs must be unique within a bar.");
            return std::nullopt;
        }

        items.push_back(std::move(*item));
    }

    return NativeInfoBarPlan{
        .id               = std::move(id),
        .background_color = background_color,
        .items            = std::move(items),
    };
}

[[nodiscard]] std::optional<PixelRect> parse_pixel_rect(const Json        &value,
                                                        const std::string &path,
                                                        ParseContext      &context,
                                                        bool               require_positive_size)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *x_value      = required_member(value, "x", path, context);
    const Json *y_value      = required_member(value, "y", path, context);
    const Json *width_value  = required_member(value, "width", path, context);
    const Json *height_value = required_member(value, "height", path, context);
    if (x_value == nullptr || y_value == nullptr || width_value == nullptr
        || height_value == nullptr) {
        return std::nullopt;
    }

    std::int32_t  x      = 0;
    std::int32_t  y      = 0;
    std::uint32_t width  = 0;
    std::uint32_t height = 0;
    if (!parse_int32(*x_value, property_path(path, "x"), context, x)
        || !parse_int32(*y_value, property_path(path, "y"), context, y)
        || !parse_uint32(*width_value, property_path(path, "width"), context, width)
        || !parse_uint32(*height_value, property_path(path, "height"), context, height)) {
        return std::nullopt;
    }

    if (require_positive_size && (width == 0 || height == 0)) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     path,
                     "Expected a rectangle with positive width and height.");
        return std::nullopt;
    }

    return PixelRect{
        .x      = x,
        .y      = y,
        .width  = width,
        .height = height,
    };
}

[[nodiscard]] bool is_rect_within_canvas(const PixelRect &bounds, const PixelSize &canvas_size)
{
    if (bounds.x < 0 || bounds.y < 0) {
        return false;
    }

    const auto right  = static_cast<std::uint64_t>(bounds.x) + bounds.width;
    const auto bottom = static_cast<std::uint64_t>(bounds.y) + bounds.height;
    return right <= canvas_size.width && bottom <= canvas_size.height;
}

[[nodiscard]] std::optional<ResolvedFrameSide> parse_resolved_frame_side(
    const Json &value, const std::string &path, const PixelSize &canvas_size, ParseContext &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *type_value   = required_member(value, "type", path, context);
    const Json *bounds_value = required_member(value, "bounds", path, context);
    if (type_value == nullptr || bounds_value == nullptr) {
        return std::nullopt;
    }

    const auto type = parse_frame_side_type(*type_value, property_path(path, "type"), context);
    const auto bounds =
        parse_pixel_rect(*bounds_value, property_path(path, "bounds"), context, false);
    if (!type.has_value() || !bounds.has_value()) {
        return std::nullopt;
    }

    std::optional<NativeArgbColor> native_color;
    if (!parse_optional_color_member(value, "color", path, context, native_color)) {
        return std::nullopt;
    }

    std::optional<std::string> placement_id;
    if (const Json *placement_value = optional_member(value, "placementId");
        placement_value != nullptr) {
        std::string parsed_placement_id;
        if (!parse_nonblank_string(*placement_value,
                                   property_path(path, "placementId"),
                                   context,
                                   parsed_placement_id)) {
            return std::nullopt;
        }

        placement_id = std::move(parsed_placement_id);
    }

    const bool has_positive_size = bounds->width > 0 && bounds->height > 0;
    if (*type == FrameSideType::Border) {
        if (!has_positive_size || !native_color.has_value() || placement_id.has_value()
            || !is_rect_within_canvas(*bounds, canvas_size)) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidResolvedLayout,
                         path,
                         "A border side requires an in-canvas positive bounds rectangle and color, "
                         "but no placementId.");
            return std::nullopt;
        }
    } else if (*type == FrameSideType::InfoBar) {
        if (!has_positive_size || native_color.has_value() || !placement_id.has_value()
            || !is_rect_within_canvas(*bounds, canvas_size)) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidResolvedLayout,
                         path,
                         "An information-bar side requires an in-canvas positive bounds rectangle "
                         "and placementId, but no color.");
            return std::nullopt;
        }
    } else if (bounds->width != 0 || bounds->height != 0 || native_color.has_value()
               || placement_id.has_value()) {
        context.fail(
            NativeRenderRequestParseErrorCode::InvalidResolvedLayout,
            path,
            "A none frame side must use empty bounds and cannot declare color or placementId.");
        return std::nullopt;
    }

    std::optional<SrgbRgbaColor> color;
    if (native_color.has_value()) {
        color = SrgbRgbaColor{
            .red   = native_color->red,
            .green = native_color->green,
            .blue  = native_color->blue,
            .alpha = native_color->alpha,
        };
    }

    return ResolvedFrameSide{
        .type        = *type,
        .bounds      = *bounds,
        .color       = color,
        .info_bar_id = std::move(placement_id),
    };
}

[[nodiscard]] std::optional<ResolvedOverlay>
parse_resolved_overlay(const Json &value, const std::string &path, ParseContext &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *id_value        = required_member(value, "id", path, context);
    const Json *bounds_value    = required_member(value, "bounds", path, context);
    const Json *placement_value = required_member(value, "placementId", path, context);
    if (id_value == nullptr || bounds_value == nullptr || placement_value == nullptr) {
        return std::nullopt;
    }

    std::string id;
    std::string placement_id;
    if (!parse_nonblank_string(*id_value, property_path(path, "id"), context, id)
        || !parse_nonblank_string(
            *placement_value, property_path(path, "placementId"), context, placement_id)) {
        return std::nullopt;
    }

    const auto bounds =
        parse_pixel_rect(*bounds_value, property_path(path, "bounds"), context, true);
    if (!bounds.has_value()) {
        return std::nullopt;
    }

    return ResolvedOverlay{
        .id          = std::move(id),
        .bounds      = *bounds,
        .info_bar_id = std::move(placement_id),
    };
}

[[nodiscard]] std::optional<NativeNormalizedCropRect>
parse_normalized_crop_rect(const Json &value, const std::string &path, ParseContext &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *x_value      = required_member(value, "x", path, context);
    const Json *y_value      = required_member(value, "y", path, context);
    const Json *width_value  = required_member(value, "width", path, context);
    const Json *height_value = required_member(value, "height", path, context);
    if (x_value == nullptr || y_value == nullptr || width_value == nullptr
        || height_value == nullptr) {
        return std::nullopt;
    }

    NativeNormalizedCropRect crop{};
    if (!parse_number(*x_value, property_path(path, "x"), context, crop.x)
        || !parse_number(*y_value, property_path(path, "y"), context, crop.y)
        || !parse_number(*width_value, property_path(path, "width"), context, crop.width)
        || !parse_number(*height_value, property_path(path, "height"), context, crop.height)) {
        return std::nullopt;
    }

    if (!is_valid_normalized_crop_rect(crop)) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     path,
                     "Normalized sourceCrop requires finite x/y in [0, 1), positive width/height, "
                     "and bounds within [0, 1].");
        return std::nullopt;
    }

    crop = normalize_crop_rect(crop);
    if (crop.width <= 0.0 || crop.height <= 0.0) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     path,
                     "Normalized sourceCrop collapsed to zero width or height after clamping.");
        return std::nullopt;
    }

    return crop;
}

[[nodiscard]] std::optional<NativeRenderViewport>
parse_render_viewport(const Json                                    &value,
                      const std::string                             &path,
                      const NativePixelSize                         &source_image_size,
                      const std::optional<NativeNormalizedCropRect> &source_crop,
                      ParseContext                                  &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *virtual_width_value  = required_member(value, "virtualCanvasWidthPx", path, context);
    const Json *virtual_height_value = required_member(value, "virtualCanvasHeightPx", path, context);
    const Json *photo_bounds_value   = required_member(value, "photoBoundsPx", path, context);
    const Json *origin_x_value       = required_member(value, "originXPx", path, context);
    const Json *origin_y_value       = required_member(value, "originYPx", path, context);
    const Json *output_size_value    = required_member(value, "outputSize", path, context);
    if (virtual_width_value == nullptr || virtual_height_value == nullptr
        || photo_bounds_value == nullptr || origin_x_value == nullptr || origin_y_value == nullptr
        || output_size_value == nullptr) {
        return std::nullopt;
    }

    NativeRenderViewport viewport{};
    if (!parse_number(*virtual_width_value,
                      property_path(path, "virtualCanvasWidthPx"),
                      context,
                      viewport.virtual_canvas_width_px)
        || !parse_number(*virtual_height_value,
                         property_path(path, "virtualCanvasHeightPx"),
                         context,
                         viewport.virtual_canvas_height_px)
        || !parse_number(*origin_x_value, property_path(path, "originXPx"), context, viewport.origin_x_px)
        || !parse_number(*origin_y_value, property_path(path, "originYPx"), context, viewport.origin_y_px)) {
        return std::nullopt;
    }

    if (viewport.virtual_canvas_width_px <= 0.0 || viewport.virtual_canvas_height_px <= 0.0) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     path,
                     "Viewport virtual canvas dimensions must be positive and finite.");
        return std::nullopt;
    }

    const auto photo_bounds = parse_content_pixel_rect(
        *photo_bounds_value, property_path(path, "photoBoundsPx"), context);
    const auto output_size =
        parse_pixel_size(*output_size_value, property_path(path, "outputSize"), context);
    if (!photo_bounds.has_value() || !output_size.has_value()) {
        return std::nullopt;
    }

    viewport.photo_bounds_px = *photo_bounds;
    viewport.output_size     = PixelSize{
            .width  = static_cast<std::uint32_t>(output_size->width),
            .height = static_cast<std::uint32_t>(output_size->height),
    };

    constexpr double k_boundary_epsilon = 1e-3;
    if (viewport.photo_bounds_px.x < -k_boundary_epsilon
        || viewport.photo_bounds_px.y < -k_boundary_epsilon
        || viewport.photo_bounds_px.x + viewport.photo_bounds_px.width
               > viewport.virtual_canvas_width_px + k_boundary_epsilon
        || viewport.photo_bounds_px.y + viewport.photo_bounds_px.height
               > viewport.virtual_canvas_height_px + k_boundary_epsilon) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     property_path(path, "photoBoundsPx"),
                     "Viewport photo bounds must lie within the virtual canvas.");
        return std::nullopt;
    }

    if (!preserves_cropped_aspect_ratio(static_cast<double>(source_image_size.width),
                                        static_cast<double>(source_image_size.height),
                                        source_crop,
                                        viewport.photo_bounds_px.width,
                                        viewport.photo_bounds_px.height)) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     property_path(path, "photoBoundsPx"),
                     "Viewport photo bounds must preserve the cropped source aspect ratio.");
        return std::nullopt;
    }

    return viewport;
}

[[nodiscard]] std::optional<ResolvedLayout>
parse_resolved_layout(const Json                                    &value,
                      const std::string                             &path,
                      const NativePixelSize                         &source_image_size,
                      const std::optional<NativeNormalizedCropRect> &source_crop,
                      bool                                           allow_photo_scaling,
                      bool                                           viewport_mode,
                      ParseContext                                  &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *canvas_size_value  = required_member(value, "canvasSize", path, context);
    const Json *image_bounds_value = required_member(value, "imageBounds", path, context);
    const Json *frame_value        = required_member(value, "frame", path, context);
    const Json *overlays_value     = required_member(value, "overlays", path, context);
    if (canvas_size_value == nullptr || image_bounds_value == nullptr || frame_value == nullptr
        || overlays_value == nullptr) {
        return std::nullopt;
    }

    const auto native_canvas_size =
        parse_pixel_size(*canvas_size_value, property_path(path, "canvasSize"), context);
    if (!native_canvas_size.has_value()) {
        return std::nullopt;
    }

    const PixelSize canvas_size{
        .width  = static_cast<std::uint32_t>(native_canvas_size->width),
        .height = static_cast<std::uint32_t>(native_canvas_size->height),
    };
    const auto image_bounds =
        parse_pixel_rect(*image_bounds_value, property_path(path, "imageBounds"), context, true);
    if (!image_bounds.has_value()) {
        return std::nullopt;
    }
    if (!viewport_mode) {
        if (!is_rect_within_canvas(*image_bounds, canvas_size)
            || (!allow_photo_scaling
                && (image_bounds->width != static_cast<std::uint32_t>(source_image_size.width)
                    || image_bounds->height != static_cast<std::uint32_t>(source_image_size.height)))) {
            context.fail(
                NativeRenderRequestParseErrorCode::InvalidResolvedLayout,
                property_path(path, "imageBounds"),
                "Image bounds must be positive, inside canvasSize, and equal the input pixel size.");
            return std::nullopt;
        }

        if (allow_photo_scaling
            && !preserves_cropped_aspect_ratio(static_cast<double>(source_image_size.width),
                                               static_cast<double>(source_image_size.height),
                                               source_crop,
                                               static_cast<double>(image_bounds->width),
                                               static_cast<double>(image_bounds->height))) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidResolvedLayout,
                         property_path(path, "imageBounds"),
                         "Photo bounds must retain the cropped source aspect ratio within rounding "
                         "tolerance.");
            return std::nullopt;
        }
    }

    if (!ensure_object(*frame_value, property_path(path, "frame"), context)) {
        return std::nullopt;
    }

    const auto  frame_path   = property_path(path, "frame");
    const Json *top_value    = required_member(*frame_value, "top", frame_path, context);
    const Json *right_value  = required_member(*frame_value, "right", frame_path, context);
    const Json *bottom_value = required_member(*frame_value, "bottom", frame_path, context);
    const Json *left_value   = required_member(*frame_value, "left", frame_path, context);
    if (top_value == nullptr || right_value == nullptr || bottom_value == nullptr
        || left_value == nullptr) {
        return std::nullopt;
    }

    auto top = parse_resolved_frame_side(
        *top_value, property_path(frame_path, "top"), canvas_size, context);
    auto right = parse_resolved_frame_side(
        *right_value, property_path(frame_path, "right"), canvas_size, context);
    auto bottom = parse_resolved_frame_side(
        *bottom_value, property_path(frame_path, "bottom"), canvas_size, context);
    auto left = parse_resolved_frame_side(
        *left_value, property_path(frame_path, "left"), canvas_size, context);
    if (!top.has_value() || !right.has_value() || !bottom.has_value() || !left.has_value()) {
        return std::nullopt;
    }

    if (!overlays_value->is_array()) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyType,
                     property_path(path, "overlays"),
                     "Expected an array of resolved overlay placements.");
        return std::nullopt;
    }

    std::vector<ResolvedOverlay> overlays;
    overlays.reserve(overlays_value->size());
    std::unordered_set<std::string> overlay_ids;
    const auto                      overlays_path = property_path(path, "overlays");
    for (std::size_t index = 0; index < overlays_value->size(); ++index) {
        const auto overlay_path = index_path(overlays_path, index);
        auto overlay = parse_resolved_overlay((*overlays_value)[index], overlay_path, context);
        if (!overlay.has_value()) {
            return std::nullopt;
        }

        if (!overlay_ids.insert(overlay->id).second) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                         property_path(overlay_path, "id"),
                         "Resolved overlay IDs must be unique.");
            return std::nullopt;
        }

        overlays.push_back(std::move(*overlay));
    }

    return ResolvedLayout{
        .canvas_size  = canvas_size,
        .image_bounds = *image_bounds,
        .top          = std::move(*top),
        .right        = std::move(*right),
        .bottom       = std::move(*bottom),
        .left         = std::move(*left),
        .overlays     = std::move(overlays),
    };
}

[[nodiscard]] std::optional<NativeCompositionPlan>
parse_composition_plan(const Json            &value,
                       const std::string     &path,
                       const NativePixelSize &source_image_size,
                       ParseContext          &context,
                       bool                   allow_viewport = false)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    if (optional_member(value, "effectiveTemplate") != nullptr
        || optional_member(value, "infoBars") != nullptr) {
        context.fail(NativeRenderRequestParseErrorCode::UnsupportedContractVersion,
                     path,
                     "Version 5 accepts final layout and infoBarPlacements; legacy "
                     "effectiveTemplate/infoBars payload fields are not supported.");
        return std::nullopt;
    }

    const Json *layout_value = required_member(value, "layout", path, context);
    const Json *info_bar_placements_value =
        required_member(value, "infoBarPlacements", path, context);
    if (layout_value == nullptr || info_bar_placements_value == nullptr) {
        return std::nullopt;
    }

    NativeBackgroundPlan background;
    if (const Json *background_value = optional_member(value, "background");
        background_value != nullptr) {
        const auto parsed_background =
            parse_background_plan(*background_value, property_path(path, "background"), context);
        if (!parsed_background.has_value()) {
            return std::nullopt;
        }

        background = *parsed_background;
    }

    std::optional<NativePhotoPlan> photo;
    if (value.contains("photo") && !value.at("photo").is_null()) {
        const auto  photo_path  = property_path(path, "photo");
        const auto &photo_value = value["photo"];
        if (!ensure_object(photo_value, photo_path, context)) {
            return std::nullopt;
        }
        const auto *radius_value =
            required_member(photo_value, "cornerRadiusPx", photo_path, context);
        double radius = 0.0;
        if (radius_value == nullptr
            || !parse_number(
                *radius_value, property_path(photo_path, "cornerRadiusPx"), context, radius)) {
            return std::nullopt;
        }
        if (radius < 0.0) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                         property_path(photo_path, "cornerRadiusPx"),
                         "Photo corner radius must be nonnegative and finite.");
            return std::nullopt;
        }
        std::optional<NativeNormalizedCropRect> source_crop;
        if (const auto *crop_value = optional_member(photo_value, "sourceCrop");
            crop_value != nullptr) {
            source_crop = parse_normalized_crop_rect(
                *crop_value, property_path(photo_path, "sourceCrop"), context);
            if (!source_crop.has_value()) {
                return std::nullopt;
            }
        }
        std::optional<NativePhotoShadow> shadow;
        if (const auto *shadow_value = optional_member(photo_value, "shadow");
            shadow_value != nullptr) {
            const auto shadow_path = property_path(photo_path, "shadow");
            if (!ensure_object(*shadow_value, shadow_path, context)) {
                return std::nullopt;
            }
            const auto *blur_radius_value =
                required_member(*shadow_value, "blurRadiusPx", shadow_path, context);
            const auto *opacity_value =
                required_member(*shadow_value, "opacity", shadow_path, context);
            double blur_radius_px = 0.0;
            double opacity        = 0.0;
            if (blur_radius_value == nullptr || opacity_value == nullptr
                || !parse_number(*blur_radius_value,
                                 property_path(shadow_path, "blurRadiusPx"),
                                 context,
                                 blur_radius_px)
                || !parse_number(
                    *opacity_value, property_path(shadow_path, "opacity"), context, opacity)) {
                return std::nullopt;
            }
            if (blur_radius_px < 0.0) {
                context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                             property_path(shadow_path, "blurRadiusPx"),
                             "Photo shadow blurRadiusPx must be nonnegative and finite.");
                return std::nullopt;
            }
            if (opacity < 0.0 || opacity > 1.0) {
                context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                             property_path(shadow_path, "opacity"),
                             "Photo shadow opacity must be between 0 and 1.");
                return std::nullopt;
            }
            shadow = NativePhotoShadow{
                .blur_radius_px = blur_radius_px == 0.0 ? 0.0 : blur_radius_px,
                .opacity        = opacity == 0.0 ? 0.0 : opacity,
            };
        }
        photo = NativePhotoPlan{
            .corner_radius_px = radius == 0.0 ? 0.0 : radius,
            .source_crop      = source_crop,
            .shadow           = shadow,
        };
    }

    const std::optional<NativeNormalizedCropRect> source_crop =
        photo.has_value() ? photo->source_crop : std::nullopt;

    std::optional<NativeRenderViewport> viewport;
    if (value.contains("viewport") && !value.at("viewport").is_null()) {
        const auto viewport_path = property_path(path, "viewport");
        if (!allow_viewport) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                         viewport_path,
                         "Viewport ROI rendering is supported only for preview compositions.");
            return std::nullopt;
        }
        viewport = parse_render_viewport(
            value.at("viewport"), viewport_path, source_image_size, source_crop, context);
        if (!viewport.has_value()) {
            return std::nullopt;
        }
    }

    auto layout = parse_resolved_layout(*layout_value,
                                        property_path(path, "layout"),
                                        source_image_size,
                                        source_crop,
                                        photo.has_value(),
                                        viewport.has_value(),
                                        context);
    if (!layout.has_value()) {
        return std::nullopt;
    }
    if (viewport.has_value()
        && (layout->canvas_size.width != viewport->output_size.width
            || layout->canvas_size.height != viewport->output_size.height)) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidResolvedLayout,
                     property_path(path, "layout.canvasSize"),
                     "Viewport composition canvasSize must match viewport.outputSize.");
        return std::nullopt;
    }
    if (photo.has_value()) {
        const double photo_short_edge = viewport.has_value()
                                            ? std::min(viewport->photo_bounds_px.width,
                                                       viewport->photo_bounds_px.height)
                                            : static_cast<double>(std::min(layout->image_bounds.width,
                                                                           layout->image_bounds.height));
        if (photo->corner_radius_px > photo_short_edge / 2.0) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                         property_path(path, "photo.cornerRadiusPx"),
                         "Photo corner radius cannot exceed half the target short edge.");
            return std::nullopt;
        }
    }

    if (!info_bar_placements_value->is_array()) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyType,
                     property_path(path, "infoBarPlacements"),
                     "Expected an array of resolved information-bar placement plans.");
        return std::nullopt;
    }

    std::vector<NativeInfoBarPlan> info_bars;
    info_bars.reserve(info_bar_placements_value->size());
    std::unordered_set<std::string> info_bar_ids;
    const auto                      info_bars_path = property_path(path, "infoBarPlacements");
    for (std::size_t index = 0; index < info_bar_placements_value->size(); ++index) {
        const auto info_bar_path = index_path(info_bars_path, index);
        auto       info_bar =
            parse_info_bar_plan((*info_bar_placements_value)[index], info_bar_path, context);
        if (!info_bar.has_value()) {
            return std::nullopt;
        }

        if (!info_bar_ids.insert(info_bar->id).second) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                         property_path(info_bar_path, "id"),
                         "Information-bar placement IDs must be unique.");
            return std::nullopt;
        }

        info_bars.push_back(std::move(*info_bar));
    }

    std::unordered_set<std::string> layout_placement_ids;
    const auto                      add_frame_placement = [&context,
                                      &layout_placement_ids](const ResolvedFrameSide &side,
                                                             const std::string       &side_path) {
        if (side.type != FrameSideType::InfoBar) {
            return true;
        }

        return layout_placement_ids.insert(*side.info_bar_id).second
               || context.fail(
                   NativeRenderRequestParseErrorCode::InvalidResolvedLayout,
                   property_path(side_path, "placementId"),
                   "Each resolved information-bar placement must have a unique placementId.");
    };
    const auto layout_path = property_path(path, "layout");
    const auto frame_path  = property_path(layout_path, "frame");
    if (!add_frame_placement(layout->top, property_path(frame_path, "top"))
        || !add_frame_placement(layout->right, property_path(frame_path, "right"))
        || !add_frame_placement(layout->bottom, property_path(frame_path, "bottom"))
        || !add_frame_placement(layout->left, property_path(frame_path, "left"))) {
        return std::nullopt;
    }

    const auto overlays_path = property_path(layout_path, "overlays");
    for (std::size_t index = 0; index < layout->overlays.size(); ++index) {
        const auto &overlay = layout->overlays[index];
        if (!layout_placement_ids.insert(*overlay.info_bar_id).second) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidResolvedLayout,
                         property_path(index_path(overlays_path, index), "placementId"),
                         "Each resolved information-bar placement must have a unique placementId.");
            return std::nullopt;
        }
    }

    for (const auto &info_bar : info_bars) {
        if (!layout_placement_ids.erase(info_bar.id)) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidResolvedLayout,
                         property_path(path, "infoBarPlacements"),
                         "Resolved information-bar placement '" + info_bar.id
                             + "' is not referenced by layout.");
            return std::nullopt;
        }
    }

    if (!layout_placement_ids.empty()) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidResolvedLayout,
                     property_path(path, "layout"),
                     "Each layout information-bar placement must have exactly one content plan.");
        return std::nullopt;
    }

    return NativeCompositionPlan{
        .layout             = std::move(*layout),
        .info_bars          = std::move(info_bars),
        .background = background,
        .photo      = photo,
        .viewport   = viewport,
    };
}

[[nodiscard]] std::optional<NativeInputImage>
parse_input_image(const Json &value, const std::string &path, ParseContext &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *path_value       = required_member(value, "path", path, context);
    const Json *format_value     = required_member(value, "format", path, context);
    const Json *pixel_size_value = required_member(value, "pixelSize", path, context);
    if (path_value == nullptr || format_value == nullptr || pixel_size_value == nullptr) {
        return std::nullopt;
    }

    std::string image_path;
    if (!parse_nonblank_string(*path_value, property_path(path, "path"), context, image_path)) {
        return std::nullopt;
    }

    const auto format = parse_image_format(*format_value, property_path(path, "format"), context);
    const auto pixel_size =
        parse_pixel_size(*pixel_size_value, property_path(path, "pixelSize"), context);
    if (!format.has_value() || !pixel_size.has_value()) {
        return std::nullopt;
    }

    return NativeInputImage{
        .path       = std::move(image_path),
        .format     = *format,
        .pixel_size = *pixel_size,
    };
}

[[nodiscard]] std::optional<NativeOutputImage>
parse_output_image(const Json &value, const std::string &path, ParseContext &context)
{
    if (!ensure_object(value, path, context)) {
        return std::nullopt;
    }

    const Json *path_value   = required_member(value, "path", path, context);
    const Json *format_value = required_member(value, "format", path, context);
    if (path_value == nullptr || format_value == nullptr) {
        return std::nullopt;
    }

    std::string output_path;
    if (!parse_nonblank_string(*path_value, property_path(path, "path"), context, output_path)) {
        return std::nullopt;
    }

    const auto format = parse_image_format(*format_value, property_path(path, "format"), context);
    if (!format.has_value()) {
        return std::nullopt;
    }

    std::optional<std::int32_t> jpeg_quality;
    if (const Json *jpeg_quality_value = optional_member(value, "jpegQuality");
        jpeg_quality_value != nullptr) {
        std::int32_t parsed_quality = 0;
        if (!parse_nonnegative_int32(
                *jpeg_quality_value, property_path(path, "jpegQuality"), context, parsed_quality)) {
            return std::nullopt;
        }

        if (parsed_quality > 100) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                         property_path(path, "jpegQuality"),
                         "JPEG quality must be between 0 and 100.");
            return std::nullopt;
        }

        jpeg_quality = parsed_quality;
    }

    if (*format == NativeImageFormat::Jpeg && !jpeg_quality.has_value()) {
        context.fail(NativeRenderRequestParseErrorCode::MissingRequiredProperty,
                     property_path(path, "jpegQuality"),
                     "JPEG output requires a jpegQuality value.");
        return std::nullopt;
    }

    if (*format == NativeImageFormat::Png && jpeg_quality.has_value()) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                     property_path(path, "jpegQuality"),
                     "PNG output cannot declare JPEG quality.");
        return std::nullopt;
    }

    return NativeOutputImage{
        .path         = std::move(output_path),
        .format       = *format,
        .jpeg_quality = jpeg_quality,
    };
}

[[nodiscard]] std::optional<NativeRenderRequest> parse_request(
    const Json &root, std::optional<std::uint32_t> envelope_version, ParseContext &context)
{
    if (!root.is_object()) {
        context.fail(NativeRenderRequestParseErrorCode::InvalidRoot,
                     "$",
                     "The native render request root must be a JSON object.");
        return std::nullopt;
    }

    const Json *version_value     = required_member(root, "contractVersion", "$", context);
    const Json *input_value       = required_member(root, "input", "$", context);
    const Json *output_value      = required_member(root, "output", "$", context);
    const Json *composition_value = required_member(root, "composition", "$", context);
    if (version_value == nullptr || input_value == nullptr || output_value == nullptr
        || composition_value == nullptr) {
        return std::nullopt;
    }

    std::int32_t contract_version = 0;
    if (!parse_int32(*version_value, "$.contractVersion", context, contract_version)) {
        return std::nullopt;
    }

    if (!is_supported_render_contract_version(static_cast<std::uint32_t>(contract_version))) {
        context.fail(NativeRenderRequestParseErrorCode::UnsupportedContractVersion,
                     "$.contractVersion",
                     "Unsupported native render contract version.");
        return std::nullopt;
    }

    if (envelope_version.has_value()
        && static_cast<std::uint32_t>(contract_version) != *envelope_version) {
        context.fail(NativeRenderRequestParseErrorCode::ContractVersionMismatch,
                     "$.contractVersion",
                     "The JSON and envelope contract versions must match.");
        return std::nullopt;
    }

    auto input  = parse_input_image(*input_value, "$.input", context);
    auto output = parse_output_image(*output_value, "$.output", context);
    if (!input.has_value() || !output.has_value()) {
        return std::nullopt;
    }

    auto composition =
        parse_composition_plan(*composition_value, "$.composition", input->pixel_size, context);
    if (!input.has_value() || !output.has_value() || !composition.has_value()) {
        return std::nullopt;
    }

    return NativeRenderRequest{
        .contract_version = static_cast<std::uint32_t>(contract_version),
        .input            = std::move(*input),
        .output           = std::move(*output),
        .composition      = std::move(*composition),
    };
}

[[nodiscard]] NativeRenderRequestParseResult
parse_request_payload(std::string_view payload, std::optional<std::uint32_t> envelope_version)
{
    try {
        const auto root = Json::parse(payload.begin(), payload.end(), nullptr, false);
        if (root.is_discarded()) {
            return make_failure(NativeRenderRequestParseErrorCode::InvalidJson,
                                "$",
                                "The render request payload is not valid UTF-8 JSON.");
        }

        ParseContext context;
        auto         request = parse_request(root, envelope_version, context);
        if (!request.has_value()) {
            return context.failure();
        }

        NativeRenderRequestParseResult result;
        result.request = std::move(*request);
        return result;
    } catch (const nlohmann::json::exception &exception) {
        return make_failure(
            NativeRenderRequestParseErrorCode::InvalidPropertyValue, "$", exception.what());
    }
}

} // namespace

bool is_valid_normalized_crop_rect(const NativeNormalizedCropRect &crop) noexcept
{
    constexpr double k_bound_epsilon = 1e-6;
    return std::isfinite(crop.x) && std::isfinite(crop.y) && std::isfinite(crop.width)
           && std::isfinite(crop.height) && crop.x >= 0.0 && crop.x < 1.0 && crop.y >= 0.0
           && crop.y < 1.0 && crop.width > 0.0 && crop.height > 0.0
           && crop.x + crop.width <= 1.0 + k_bound_epsilon
           && crop.y + crop.height <= 1.0 + k_bound_epsilon;
}

NativeNormalizedCropRect normalize_crop_rect(const NativeNormalizedCropRect &crop) noexcept
{
    const auto canonicalize_zero = [](double value) noexcept {
        return value == 0.0 ? 0.0 : value;
    };
    const auto x      = canonicalize_zero(std::clamp(crop.x, 0.0, 1.0));
    const auto y      = canonicalize_zero(std::clamp(crop.y, 0.0, 1.0));
    const auto width  = canonicalize_zero(std::clamp(crop.width, 0.0, 1.0 - x));
    const auto height = canonicalize_zero(std::clamp(crop.height, 0.0, 1.0 - y));
    return NativeNormalizedCropRect{
        .x      = x,
        .y      = y,
        .width  = width,
        .height = height,
    };
}

bool preserves_cropped_aspect_ratio(double                                         source_width,
                                    double                                         source_height,
                                    const std::optional<NativeNormalizedCropRect> &source_crop,
                                    double                                         target_width,
                                    double                                         target_height) noexcept
{
    if (!std::isfinite(source_width) || !std::isfinite(source_height)
        || !std::isfinite(target_width) || !std::isfinite(target_height) || source_width <= 0.0
        || source_height <= 0.0 || target_width <= 0.0 || target_height <= 0.0) {
        return false;
    }

    double crop_w = 1.0;
    double crop_h = 1.0;
    if (source_crop.has_value()) {
        if (!is_valid_normalized_crop_rect(*source_crop)) {
            return false;
        }
        const auto normalized = normalize_crop_rect(*source_crop);
        if (normalized.width <= 0.0 || normalized.height <= 0.0) {
            return false;
        }
        crop_w = normalized.width;
        crop_h = normalized.height;
    }

    const auto min_src_w = std::max(0.5, source_width - 0.5);
    const auto max_src_w = source_width + 0.5;
    const auto min_src_h = std::max(0.5, source_height - 0.5);
    const auto max_src_h = source_height + 0.5;

    const auto min_ratio = (min_src_w * crop_w) / (max_src_h * crop_h);
    const auto max_ratio = (max_src_w * crop_w) / (min_src_h * crop_h);

    const bool width_within_tolerance =
        target_width >= min_ratio * target_height - 1.0
        && target_width <= max_ratio * target_height + 1.0;
    const bool height_within_tolerance =
        target_height >= target_width / max_ratio - 1.0
        && target_height <= target_width / min_ratio + 1.0;

    return width_within_tolerance || height_within_tolerance;
}

NativeRenderRequestParseResult parse_native_render_request(const RenderRequestEnvelope &envelope)
{
    if (validate_render_request_envelope(envelope)
        != RenderRequestEnvelopeValidationResult::Valid) {
        return make_failure(NativeRenderRequestParseErrorCode::InvalidEnvelope,
                            "$",
                            "The render request envelope is invalid.");
    }
    return parse_request_payload(
        std::string_view(reinterpret_cast<const char *>(envelope.payload), envelope.payload_size),
        envelope.contract_version);
}

NativeRenderRequestParseResult parse_native_render_request(std::string_view request_json_utf8)
{
    if (request_json_utf8.empty()) {
        return make_failure(NativeRenderRequestParseErrorCode::InvalidEnvelope,
                            "$",
                            "The render request payload is empty.");
    }
    return parse_request_payload(request_json_utf8, std::nullopt);
}

NativeTextMeasurementItemParseResult
parse_native_text_measurement_item(std::string_view text_item_json_utf8)
{
    ParseContext context;
    try {
        const auto root =
            Json::parse(text_item_json_utf8.begin(), text_item_json_utf8.end(), nullptr, false);
        if (root.is_discarded()) {
            context.fail(NativeRenderRequestParseErrorCode::InvalidJson,
                         "$",
                         "The text measurement item is not valid UTF-8 JSON.");
            return context.text_measurement_failure();
        }
        auto item = parse_info_bar_item(root, "$", context, true);
        if (!item.has_value()) {
            return context.text_measurement_failure();
        }
        auto *text = std::get_if<NativeTextInfoBarItem>(&*item);
        if (text == nullptr) {
            context.fail(NativeRenderRequestParseErrorCode::UnsupportedItemType,
                         "$.type",
                         "Text measurement requires a text item.");
            return context.text_measurement_failure();
        }
        return NativeTextMeasurementItemParseResult{.item = std::move(*text)};
    } catch (const nlohmann::json::exception &exception) {
        context.fail(
            NativeRenderRequestParseErrorCode::InvalidPropertyValue, "$", exception.what());
        return context.text_measurement_failure();
    }
}

NativePreviewCompositionParseResult
parse_native_preview_composition(std::string_view composition_json_utf8,
                                 NativePixelSize  source_image_size)
{
    if (composition_json_utf8.empty()) {
        return make_preview_failure(NativeRenderRequestParseErrorCode::InvalidEnvelope,
                                    "$.composition",
                                    "The preview composition payload is empty.");
    }

    if (source_image_size.width <= 0 || source_image_size.height <= 0) {
        return make_preview_failure(
            NativeRenderRequestParseErrorCode::InvalidResolvedLayout,
            "$.composition.layout.imageBounds",
            "Preview composition requires positive source pixel dimensions.");
    }

    try {
        const auto root =
            Json::parse(composition_json_utf8.begin(), composition_json_utf8.end(), nullptr, false);
        if (root.is_discarded()) {
            return make_preview_failure(NativeRenderRequestParseErrorCode::InvalidJson,
                                        "$.composition",
                                        "The preview composition payload is not valid UTF-8 JSON.");
        }

        ParseContext context;
        auto         composition = parse_composition_plan(
            root, "$.composition", source_image_size, context, true);
        if (!composition.has_value()) {
            return context.preview_failure();
        }

        return NativePreviewCompositionParseResult{
            .composition = std::move(*composition),
        };
    } catch (const nlohmann::json::exception &exception) {
        return make_preview_failure(NativeRenderRequestParseErrorCode::InvalidPropertyValue,
                                    "$.composition",
                                    exception.what());
    }
}

} // namespace watermark::core
