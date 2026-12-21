#include "watermark_core/raster_frame_renderer.h"

#include <algorithm>
#include <array>
#include <bit>
#include <chrono>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <exception>
#include <limits>
#include <new>
#include <optional>
#include <string>
#include <type_traits>
#include <unordered_set>
#include <utility>
#include <vector>

#include "watermark_core/color_compositor.h"
#include "watermark_core/info_bar_logo_renderer.h"
#include "watermark_core/pixel_buffer.h"

#include "rounded_int64_conversion.h"

namespace watermark::core {
namespace {

using detail::try_ceil_to_int64;
using detail::try_floor_to_int64;
using detail::try_round_to_int64;

using ImageRenderResult = ImageResult<DecodedImage>;
using SteadyClock       = std::chrono::steady_clock;

[[nodiscard]] std::uint64_t
elapsed_microseconds(SteadyClock::time_point started,
                     SteadyClock::time_point completed = SteadyClock::now()) noexcept
{
    return static_cast<std::uint64_t>(
        std::chrono::duration_cast<std::chrono::microseconds>(completed - started).count());
}

void add_text_timing(RasterFrameRenderTiming       &destination,
                     const InfoBarTextRenderTiming &source) noexcept
{
    destination.text_measure_microseconds += source.measurement_microseconds;
    destination.text_rasterize_microseconds += source.rasterization_microseconds;
    destination.text_composite_microseconds += source.composite_microseconds;
}

void add_logo_timing(RasterFrameRenderTiming       &destination,
                     const InfoBarLogoRenderTiming &source) noexcept
{
    destination.logo_decode_microseconds += source.decode_microseconds;
    destination.logo_resize_microseconds += source.resize_microseconds;
    destination.logo_composite_microseconds += source.composite_microseconds;
}

[[nodiscard]] std::uint64_t
accounted_render_microseconds(const RasterFrameRenderTiming &timing) noexcept
{
    return timing.canvas_allocate_microseconds + timing.canvas_clear_microseconds
           + timing.background_cover_microseconds + timing.background_blur_microseconds
           + timing.source_place_microseconds + timing.border_render_microseconds
           + timing.shadow_microseconds + timing.infobar_layout_microseconds
           + timing.text_measure_microseconds
           + timing.text_rasterize_microseconds + timing.text_composite_microseconds
           + timing.logo_decode_microseconds + timing.logo_resize_microseconds
           + timing.logo_composite_microseconds + timing.connector_render_microseconds
           + timing.color_transform_microseconds;
}

[[nodiscard]] ImageRenderResult make_failure(ImageErrorCode code, std::string message)
{
    return ImageRenderResult::failure(ImageError{
        .code    = code,
        .message = std::move(message),
    });
}

[[nodiscard]] ImageResult<void> make_void_failure(ImageErrorCode code, std::string message)
{
    return ImageResult<void>::failure(ImageError{
        .code    = code,
        .message = std::move(message),
    });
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

[[nodiscard]] bool is_valid_glyph_connector_text(const std::string &symbol) noexcept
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

[[nodiscard]] bool fits_size_t(std::uint64_t value) noexcept
{
    return value <= static_cast<std::uint64_t>(std::numeric_limits<std::size_t>::max());
}

[[nodiscard]] bool has_valid_pixel_storage(const PixelBuffer &pixels) noexcept
{
    if (pixels.is_empty() || pixels.width() == 0 || pixels.height() == 0) {
        return false;
    }

    const auto format_info = pixels.format_info();
    if (format_info.bytes_per_pixel == 0) {
        return false;
    }

    const auto bytes_per_pixel = static_cast<std::size_t>(format_info.bytes_per_pixel);
    if (pixels.width() > std::numeric_limits<std::size_t>::max() / bytes_per_pixel) {
        return false;
    }

    const auto tight_row_stride = pixels.width() * bytes_per_pixel;
    if (pixels.row_stride() < tight_row_stride) {
        return false;
    }

    if (pixels.row_stride() == 0) {
        return false;
    }

    if (pixels.height() > std::numeric_limits<std::size_t>::max() / pixels.row_stride()) {
        return false;
    }

    return pixels.size_bytes() == (pixels.row_stride() * pixels.height());
}

[[nodiscard]] bool can_allocate_canvas(PixelSize canvas_size, PixelFormat format) noexcept
{
    const auto format_info = get_pixel_format_info(format);
    if (canvas_size.width == 0 || canvas_size.height == 0 || format_info.bytes_per_pixel == 0) {
        return false;
    }

    const auto width           = static_cast<std::uint64_t>(canvas_size.width);
    const auto height          = static_cast<std::uint64_t>(canvas_size.height);
    const auto bytes_per_pixel = static_cast<std::uint64_t>(format_info.bytes_per_pixel);
    if (width
        > static_cast<std::uint64_t>(std::numeric_limits<std::size_t>::max()) / bytes_per_pixel) {
        return false;
    }

    const auto row_stride = width * bytes_per_pixel;
    return height
           <= static_cast<std::uint64_t>(std::numeric_limits<std::size_t>::max()) / row_stride;
}

[[nodiscard]] bool is_inside_canvas(const PixelRect &rectangle, PixelSize canvas_size) noexcept
{
    if (rectangle.x < 0 || rectangle.y < 0) {
        return false;
    }

    const auto x             = static_cast<std::uint64_t>(rectangle.x);
    const auto y             = static_cast<std::uint64_t>(rectangle.y);
    const auto canvas_width  = static_cast<std::uint64_t>(canvas_size.width);
    const auto canvas_height = static_cast<std::uint64_t>(canvas_size.height);
    const auto width         = static_cast<std::uint64_t>(rectangle.width);
    const auto height        = static_cast<std::uint64_t>(rectangle.height);

    return x <= canvas_width && y <= canvas_height && width <= (canvas_width - x)
           && height <= (canvas_height - y);
}

[[nodiscard]] const NativeInfoBarPlan *find_info_bar(const NativeCompositionPlan &composition,
                                                     const std::string           &id) noexcept
{
    for (const auto &info_bar : composition.info_bars) {
        if (info_bar.id == id) {
            return &info_bar;
        }
    }

    return nullptr;
}

[[nodiscard]] bool has_valid_content_rectangle(const NativeContentPixelRect &rectangle) noexcept
{
    return std::isfinite(rectangle.x) && std::isfinite(rectangle.y)
           && std::isfinite(rectangle.width) && std::isfinite(rectangle.height)
           && rectangle.width > 0.0 && rectangle.height > 0.0
           && std::isfinite(rectangle.x + rectangle.width)
           && std::isfinite(rectangle.y + rectangle.height);
}

[[nodiscard]] bool validate_info_bar_items(const NativeInfoBarPlan &info_bar, ImageError &error)
{
    std::unordered_set<std::string> item_ids;
    for (const auto &item : info_bar.items) {
        const auto valid = std::visit(
            [&item_ids](const auto &candidate) {
                if (!has_visible_character(candidate.id) || !item_ids.emplace(candidate.id).second
                    || !has_valid_content_rectangle(candidate.bounds)
                    || !has_valid_content_rectangle(candidate.clip_bounds)) {
                    return false;
                }

                using Candidate = std::decay_t<decltype(candidate)>;
                if constexpr (std::is_same_v<Candidate, NativeLogoInfoBarItem>) {
                    return has_visible_character(candidate.logo.asset_id)
                           && has_visible_character(candidate.logo.resource_path)
                           && std::isfinite(candidate.logo.intrinsic_size.width_px)
                           && candidate.logo.intrinsic_size.width_px > 0.0
                           && std::isfinite(candidate.logo.intrinsic_size.height_px)
                           && candidate.logo.intrinsic_size.height_px > 0.0
                           && (candidate.logo.format == NativeLogoFormat::Png
                               || candidate.logo.format == NativeLogoFormat::Svg
                               || candidate.logo.format == NativeLogoFormat::Jpeg);
                } else if constexpr (std::is_same_v<Candidate, NativeTextInfoBarItem>) {
                    return !candidate.text.empty() && candidate.text.find('\r') == std::string::npos
                           && candidate.text.find('\n') == std::string::npos
                           && has_visible_character(candidate.font_path)
                           && std::isfinite(candidate.font_size_px) && candidate.font_size_px > 0.0;
                } else if constexpr (std::is_same_v<Candidate, NativeConnectorInfoBarItem>) {
                    if (candidate.render_kind == NativeConnectorRenderKind::PrimitiveVerticalLine) {
                        return !candidate.symbol.has_value() && !candidate.font_path.has_value()
                               && !candidate.font_size_px.has_value();
                    }

                    if (candidate.render_kind == NativeConnectorRenderKind::Glyph) {
                        return candidate.symbol.has_value()
                               && is_valid_glyph_connector_text(*candidate.symbol)
                               && candidate.font_path.has_value()
                               && has_visible_character(*candidate.font_path)
                               && candidate.font_size_px.has_value()
                               && std::isfinite(*candidate.font_size_px)
                               && *candidate.font_size_px > 0.0;
                    }

                    return false;
                } else if constexpr (std::is_same_v<Candidate, NativeDividerInfoBarItem>) {
                    if (!candidate.decoration.has_value()) {
                        return true;
                    }
                    const auto &decoration = *candidate.decoration;
                    return std::isfinite(decoration.corner_radius_px)
                           && decoration.corner_radius_px >= 0.0
                           && std::isfinite(decoration.stroke_width_px)
                           && decoration.stroke_width_px >= 0.0
                           && (decoration.stroke_width_px == 0.0
                               || decoration.stroke_color.has_value());
                } else {
                    return false;
                }
            },
            item);
        if (!valid) {
            error = ImageError{
                .code    = ImageErrorCode::InvalidInput,
                .message = "An InfoBar item lacks valid final bounds, clipping, or rendering data.",
            };
            return false;
        }
    }

    return true;
}

[[nodiscard]] bool validate_info_bar_ids(const NativeCompositionPlan &composition,
                                         ImageError                  &error)
{
    for (std::size_t index = 0; index < composition.info_bars.size(); ++index) {
        const auto &id = composition.info_bars[index].id;
        if (!has_visible_character(id)) {
            error = ImageError{
                .code    = ImageErrorCode::InvalidInput,
                .message = "The composition contains a blank information-bar ID.",
            };
            return false;
        }

        for (std::size_t previous = 0; previous < index; ++previous) {
            if (composition.info_bars[previous].id == id) {
                error = ImageError{
                    .code    = ImageErrorCode::InvalidInput,
                    .message = "The composition contains duplicate information-bar IDs.",
                };
                return false;
            }
        }

        if (!validate_info_bar_items(composition.info_bars[index], error)) {
            return false;
        }
    }

    return true;
}

[[nodiscard]] bool validate_frame_side(const ResolvedFrameSide     &side,
                                       PixelSize                    canvas_size,
                                       const NativeCompositionPlan &composition,
                                       ImageError                  &error)
{
    if (!is_inside_canvas(side.bounds, canvas_size)) {
        error = ImageError{
            .code    = ImageErrorCode::InvalidInput,
            .message = "A structural frame-side rectangle is outside the resolved canvas.",
        };
        return false;
    }

    switch (side.type) {
        case FrameSideType::Border:
            if (!side.color.has_value() || side.info_bar_id.has_value()) {
                error = ImageError{
                    .code    = ImageErrorCode::InvalidInput,
                    .message = "A border frame side requires a color and cannot reference an "
                               "information bar.",
                };
                return false;
            }
            return true;

        case FrameSideType::InfoBar:
            if (side.color.has_value() || !side.info_bar_id.has_value()
                || !has_visible_character(*side.info_bar_id)
                || find_info_bar(composition, *side.info_bar_id) == nullptr) {
                error = ImageError{
                    .code    = ImageErrorCode::InvalidInput,
                    .message = "An information-bar frame side requires a known non-blank "
                               "information-bar ID.",
                };
                return false;
            }
            return true;

        case FrameSideType::None:
            if (side.color.has_value() || side.info_bar_id.has_value()
                || (side.bounds.width != 0 && side.bounds.height != 0)) {
                error = ImageError{
                    .code    = ImageErrorCode::InvalidInput,
                    .message = "A none frame side must have no color, no information bar, and no "
                               "visible area.",
                };
                return false;
            }
            return true;

        default:
            error = ImageError{
                .code    = ImageErrorCode::InvalidInput,
                .message = "The composition contains an unsupported frame-side type.",
            };
            return false;
    }
}

[[nodiscard]] bool validate_render_input(const DecodedImage          &source,
                                         const NativeCompositionPlan &composition,
                                         ImageError                  &error)
{
    const auto &source_pixels = source.pixels();
    if (!has_valid_pixel_storage(source_pixels)) {
        error = ImageError{
            .code    = ImageErrorCode::InvalidInput,
            .message = "Raster rendering requires a non-empty, valid source pixel buffer.",
        };
        return false;
    }

    const auto &layout = composition.layout;
    if ((composition.background.mode != NativeBackgroundMode::Solid
         && composition.background.mode != NativeBackgroundMode::Image)
        || !std::isfinite(composition.background.blur_intensity)
        || !std::isfinite(composition.background.shadow_intensity)
        || composition.background.blur_intensity < 0.0
        || composition.background.blur_intensity > 1.0
        || composition.background.shadow_intensity < 0.0
        || composition.background.shadow_intensity > 1.0
        || (composition.background.solid_color.has_value()
            && (composition.background.mode != NativeBackgroundMode::Solid
                || composition.background.solid_color->alpha != 255))) {
        error = ImageError{
            .code    = ImageErrorCode::InvalidInput,
            .message = "Background mode and intensities must use supported normalized values.",
        };
        return false;
    }

    if (layout.canvas_size.width == 0 || layout.canvas_size.height == 0
        || !fits_size_t(layout.canvas_size.width) || !fits_size_t(layout.canvas_size.height)
        || !can_allocate_canvas(layout.canvas_size, source_pixels.format())) {
        error = ImageError{
            .code    = ImageErrorCode::InvalidInput,
            .message = "Raster rendering requires positive canvas dimensions with safe PixelBuffer "
                       "storage.",
        };
        return false;
    }

    std::optional<NativeNormalizedCropRect> normalized_crop;
    if (composition.photo.has_value() && composition.photo->source_crop.has_value()) {
        const auto &raw_crop = *composition.photo->source_crop;
        if (!is_valid_normalized_crop_rect(raw_crop)) {
            error = ImageError{
                .code    = ImageErrorCode::InvalidInput,
                .message = "Photo sourceCrop must use finite normalized bounds within [0, 1].",
            };
            return false;
        }
        const auto candidate = normalize_crop_rect(raw_crop);
        if (candidate.width <= 0.0 || candidate.height <= 0.0) {
            error = ImageError{
                .code    = ImageErrorCode::InvalidInput,
                .message = "Photo sourceCrop collapsed to empty dimensions after clamping.",
            };
            return false;
        }
        normalized_crop = candidate;
    }

    if (composition.viewport.has_value()) {
        const auto &viewport = *composition.viewport;
        if (viewport.output_size.width != layout.canvas_size.width
            || viewport.output_size.height != layout.canvas_size.height
            || !std::isfinite(viewport.virtual_canvas_width_px)
            || !std::isfinite(viewport.virtual_canvas_height_px)
            || viewport.virtual_canvas_width_px <= 0.0
            || viewport.virtual_canvas_height_px <= 0.0
            || !std::isfinite(viewport.origin_x_px) || !std::isfinite(viewport.origin_y_px)
            || !std::isfinite(viewport.shadow_radius_scale) || viewport.shadow_radius_scale <= 0.0
            || !has_valid_content_rectangle(viewport.photo_bounds_px)) {
            error = ImageError{
                .code    = ImageErrorCode::InvalidInput,
                .message = "Viewport ROI requires finite virtual canvas, origin, photo bounds, "
                           "positive shadow scale, and matching output canvas size.",
            };
            return false;
        }

        constexpr double k_boundary_epsilon = 1e-3;
        const auto      &pb                 = viewport.photo_bounds_px;
        if (pb.x < -k_boundary_epsilon || pb.y < -k_boundary_epsilon
            || pb.x + pb.width > viewport.virtual_canvas_width_px + k_boundary_epsilon
            || pb.y + pb.height > viewport.virtual_canvas_height_px + k_boundary_epsilon) {
            error = ImageError{
                .code    = ImageErrorCode::InvalidInput,
                .message = "Viewport photo bounds must lie within the virtual canvas.",
            };
            return false;
        }

        if (!preserves_cropped_aspect_ratio(static_cast<double>(source_pixels.width()),
                                            static_cast<double>(source_pixels.height()),
                                            normalized_crop,
                                            pb.width,
                                            pb.height)) {
            error = ImageError{
                .code    = ImageErrorCode::InvalidInput,
                .message = "Viewport photo bounds must preserve the cropped source aspect ratio.",
            };
            return false;
        }

        if (composition.photo.has_value()) {
            const auto radius = composition.photo->corner_radius_px;
            if (!std::isfinite(radius) || radius < 0.0
                || radius > std::min(pb.width, pb.height) / 2.0) {
                error = ImageError{
                    .code    = ImageErrorCode::InvalidInput,
                    .message = "Viewport photo corner radius must be finite and within half the "
                               "photo short edge.",
                };
                return false;
            }
        }
    } else {
        if (!is_inside_canvas(layout.image_bounds, layout.canvas_size)
            || layout.image_bounds.width == 0 || layout.image_bounds.height == 0
            || (!composition.photo.has_value()
                && (layout.image_bounds.width != source_pixels.width()
                    || layout.image_bounds.height != source_pixels.height()))) {
            error = ImageError{
                .code = ImageErrorCode::InvalidInput,
                .message =
                    "Resolved image bounds must be inside the canvas and exactly match source "
                    "pixels.",
            };
            return false;
        }

        if (composition.photo.has_value()) {
            const auto radius = composition.photo->corner_radius_px;
            const auto width  = static_cast<double>(layout.image_bounds.width);
            const auto height = static_cast<double>(layout.image_bounds.height);
            if (!std::isfinite(radius) || radius < 0.0 || radius > std::min(width, height) / 2.0
                || !preserves_cropped_aspect_ratio(static_cast<double>(source_pixels.width()),
                                                   static_cast<double>(source_pixels.height()),
                                                   normalized_crop,
                                                   width,
                                                   height)) {
                error = ImageError{
                    .code = ImageErrorCode::InvalidInput,
                    .message =
                        "Photo bounds must preserve the cropped source aspect ratio within rounding "
                        "tolerance; corner radius must be finite and within half the target short "
                        "edge.",
                };
                return false;
            }
        }
    }

    if (!validate_info_bar_ids(composition, error)) {
        return false;
    }

    const std::array<const ResolvedFrameSide *, 4> structural_sides{
        &layout.top,
        &layout.right,
        &layout.bottom,
        &layout.left,
    };
    for (const auto *side : structural_sides) {
        if (!validate_frame_side(*side, layout.canvas_size, composition, error)) {
            return false;
        }
    }

    for (const auto &overlay : layout.overlays) {
        if (!has_visible_character(overlay.id)) {
            error = ImageError{
                .code    = ImageErrorCode::InvalidInput,
                .message = "The composition contains a blank overlay ID.",
            };
            return false;
        }

        if (overlay.info_bar_id.has_value()
            && (!has_visible_character(*overlay.info_bar_id)
                || find_info_bar(composition, *overlay.info_bar_id) == nullptr)) {
            error = ImageError{
                .code    = ImageErrorCode::InvalidInput,
                .message = "An overlay references an unknown or blank information-bar ID.",
            };
            return false;
        }
    }

    return true;
}

[[nodiscard]] ImageResult<void> clear_transparent_canvas(DecodedImage &destination)
{
    auto &pixels = destination.pixels();
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        auto row = pixels.row(y);
        std::fill(row.begin(), row.end(), std::byte{0});
    }

    return ImageResult<void>::success();
}

[[nodiscard]] ImageResult<void> clear_transparent_region(DecodedImage    &destination,
                                                         const PixelRect &region)
{
    auto &pixels = destination.pixels();
    if (!pixels.format_info().has_alpha || region.width == 0 || region.height == 0) {
        return ImageResult<void>::success();
    }

    const auto bytes_per_pixel = static_cast<std::size_t>(pixels.format_info().bytes_per_pixel);
    const auto first_byte      = static_cast<std::size_t>(region.x) * bytes_per_pixel;
    const auto byte_count      = static_cast<std::size_t>(region.width) * bytes_per_pixel;
    for (std::size_t y = 0; y < region.height; ++y) {
        auto row = pixels.row(static_cast<std::size_t>(region.y) + y);
        std::fill(row.begin() + static_cast<std::ptrdiff_t>(first_byte),
                  row.begin() + static_cast<std::ptrdiff_t>(first_byte + byte_count),
                  std::byte{0});
    }

    return ImageResult<void>::success();
}

[[nodiscard]] ImageResult<void> fill_opaque_white_canvas(DecodedImage &destination)
{
    const auto &pixels = destination.pixels();
    return ColorManagedCompositor::fill_srgb_rectangle(destination,
                                                       0,
                                                       0,
                                                       pixels.width(),
                                                       pixels.height(),
                                                       SrgbRgbaColor{
                                                           .red   = 255,
                                                           .green = 255,
                                                           .blue  = 255,
                                                           .alpha = 255,
                                                       });
}

struct CropWindow {
    double      begin_x = 0.0;
    double      end_x   = 0.0;
    double      begin_y = 0.0;
    double      end_y   = 0.0;
    std::size_t min_x   = 0;
    std::size_t max_x   = 0;
    std::size_t min_y   = 0;
    std::size_t max_y   = 0;

    [[nodiscard]] double width() const noexcept { return end_x - begin_x; }
    [[nodiscard]] double height() const noexcept { return end_y - begin_y; }
};

struct ExactIntegerCrop {
    std::size_t x      = 0;
    std::size_t y      = 0;
    std::size_t width  = 0;
    std::size_t height = 0;
};

[[nodiscard]] CropWindow
resolve_crop_window(const PixelBuffer &source_pixels,
                    const std::optional<NativePhotoPlan> &photo) noexcept
{
    const auto src_w = source_pixels.width();
    const auto src_h = source_pixels.height();
    if (!photo.has_value() || !photo->source_crop.has_value()) {
        return CropWindow{
            .begin_x = 0.0,
            .end_x   = static_cast<double>(src_w),
            .begin_y = 0.0,
            .end_y   = static_cast<double>(src_h),
            .min_x   = 0,
            .max_x   = src_w - 1,
            .min_y   = 0,
            .max_y   = src_h - 1,
        };
    }

    const auto crop    = normalize_crop_rect(*photo->source_crop);
    const auto begin_x = crop.x * static_cast<double>(src_w);
    const auto end_x   = (crop.x + crop.width) * static_cast<double>(src_w);
    const auto begin_y = crop.y * static_cast<double>(src_h);
    const auto end_y   = (crop.y + crop.height) * static_cast<double>(src_h);

    const auto clamp_min = [](double begin, std::size_t length) noexcept {
        const auto floor_val = static_cast<std::int64_t>(std::floor(begin));
        return static_cast<std::size_t>(
            std::clamp<std::int64_t>(floor_val, 0, static_cast<std::int64_t>(length - 1)));
    };
    const auto clamp_max = [](double end, std::size_t min_idx, std::size_t length) noexcept {
        const auto ceil_minus_one = static_cast<std::int64_t>(std::ceil(end)) - 1;
        return static_cast<std::size_t>(std::clamp<std::int64_t>(
            ceil_minus_one,
            static_cast<std::int64_t>(min_idx),
            static_cast<std::int64_t>(length - 1)));
    };

    const auto min_x = clamp_min(begin_x, src_w);
    const auto max_x = clamp_max(end_x, min_x, src_w);
    const auto min_y = clamp_min(begin_y, src_h);
    const auto max_y = clamp_max(end_y, min_y, src_h);

    return CropWindow{
        .begin_x = begin_x,
        .end_x   = end_x,
        .begin_y = begin_y,
        .end_y   = end_y,
        .min_x   = min_x,
        .max_x   = max_x,
        .min_y   = min_y,
        .max_y   = max_y,
    };
}

[[nodiscard]] std::optional<ExactIntegerCrop>
try_exact_integer_crop(const PixelBuffer &source_pixels,
                       const CropWindow  &window,
                       std::size_t        target_width,
                       std::size_t        target_height) noexcept
{
    constexpr double k_epsilon = 1e-3;
    const auto       rx0       = std::llround(window.begin_x);
    const auto       ry0       = std::llround(window.begin_y);
    const auto       rw        = std::llround(window.width());
    const auto       rh        = std::llround(window.height());
    if (rx0 < 0 || ry0 < 0 || rw <= 0 || rh <= 0) {
        return std::nullopt;
    }
    if (static_cast<std::size_t>(rw) != target_width
        || static_cast<std::size_t>(rh) != target_height) {
        return std::nullopt;
    }
    if (static_cast<std::size_t>(rx0) + target_width > source_pixels.width()
        || static_cast<std::size_t>(ry0) + target_height > source_pixels.height()) {
        return std::nullopt;
    }
    if (std::abs(window.begin_x - static_cast<double>(rx0)) > k_epsilon
        || std::abs(window.begin_y - static_cast<double>(ry0)) > k_epsilon
        || std::abs(window.width() - static_cast<double>(rw)) > k_epsilon
        || std::abs(window.height() - static_cast<double>(rh)) > k_epsilon) {
        return std::nullopt;
    }
    return ExactIntegerCrop{
        .x      = static_cast<std::size_t>(rx0),
        .y      = static_cast<std::size_t>(ry0),
        .width  = target_width,
        .height = target_height,
    };
}

[[nodiscard]] ImageResult<void> copy_opaque_source_rect(DecodedImage       &destination,
                                                        const DecodedImage &source,
                                                        std::size_t         source_x,
                                                        std::size_t         source_y,
                                                        std::size_t         width,
                                                        std::size_t         height,
                                                        std::size_t         destination_x,
                                                        std::size_t         destination_y)
{
    const auto &source_pixels      = source.pixels();
    auto       &destination_pixels = destination.pixels();
    if (source_pixels.format() != destination_pixels.format()) {
        return make_void_failure(
            ImageErrorCode::InvalidInput,
            "Opaque source copying requires matching source and destination pixel formats.");
    }

    const auto bytes_per_pixel =
        static_cast<std::size_t>(source_pixels.format_info().bytes_per_pixel);
    const auto row_bytes          = width * bytes_per_pixel;
    const auto source_offset      = source_x * bytes_per_pixel;
    const auto destination_offset = destination_x * bytes_per_pixel;

    for (std::size_t y = 0; y < height; ++y) {
        const auto source_row      = source_pixels.row(source_y + y);
        auto       destination_row = destination_pixels.row(destination_y + y);
        std::memcpy(destination_row.data() + destination_offset,
                    source_row.data() + source_offset,
                    row_bytes);
    }

    return ImageResult<void>::success();
}

[[nodiscard]] ImageResult<void> copy_opaque_source(DecodedImage       &destination,
                                                   const DecodedImage &source,
                                                   std::size_t         destination_x,
                                                   std::size_t         destination_y)
{
    return copy_opaque_source_rect(destination,
                                   source,
                                   0,
                                   0,
                                   source.pixels().width(),
                                   source.pixels().height(),
                                   destination_x,
                                   destination_y);
}

struct BackgroundPixel {
    std::uint16_t red   = 0;
    std::uint16_t green = 0;
    std::uint16_t blue  = 0;
    std::uint16_t alpha = 0;
};

constexpr std::size_t kBackgroundWorkBufferBudgetBytes    = 8U * 1024U * 1024U;
constexpr std::size_t kBackgroundScratchRetentionCapBytes = 4U * 1024U * 1024U;
constexpr double      kMaxBackgroundBlurRatio             = 0.10;

class BackgroundBlurScratch final {
public:
    void resize(std::size_t pixel_count)
    {
        work_buffer.resize(pixel_count);
    }

    [[nodiscard]] std::size_t capacity_bytes() const noexcept
    {
        if (work_buffer.capacity()
            > std::numeric_limits<std::size_t>::max() / sizeof(BackgroundPixel)) {
            return std::numeric_limits<std::size_t>::max();
        }

        return work_buffer.capacity() * sizeof(BackgroundPixel);
    }

    void release() noexcept
    {
        std::vector<BackgroundPixel> empty;
        work_buffer.swap(empty);
    }

    std::vector<BackgroundPixel> work_buffer;
};

[[nodiscard]] BackgroundBlurScratch &retained_background_blur_scratch() noexcept
{
    thread_local BackgroundBlurScratch scratch;
    return scratch;
}

[[nodiscard]] bool
is_source_pixel(std::size_t x, std::size_t y, const PixelRect &image_bounds) noexcept
{
    return x >= static_cast<std::size_t>(image_bounds.x)
           && y >= static_cast<std::size_t>(image_bounds.y)
           && x < static_cast<std::size_t>(image_bounds.x + image_bounds.width)
           && y < static_cast<std::size_t>(image_bounds.y + image_bounds.height);
}

[[nodiscard]] std::uint16_t load_background_sample(std::span<const std::byte> row,
                                                   std::size_t                offset,
                                                   std::size_t                channel,
                                                   PixelFormatInfo            format_info) noexcept
{
    if (format_info.bits_per_channel == 8) {
        return std::to_integer<std::uint8_t>(row[offset + channel]);
    }

    std::uint16_t value = 0;
    std::memcpy(&value, row.data() + offset + channel * sizeof(std::uint16_t), sizeof(value));
    return value;
}

void store_background_sample(std::span<std::byte> row,
                             std::size_t          offset,
                             std::size_t          channel,
                             PixelFormatInfo      format_info,
                             std::uint16_t        value) noexcept
{
    if (format_info.bits_per_channel == 8) {
        row[offset + channel] = static_cast<std::byte>(static_cast<std::uint8_t>(value));
        return;
    }

    std::memcpy(row.data() + offset + channel * sizeof(std::uint16_t), &value, sizeof(value));
}

[[nodiscard]] BackgroundPixel
read_background_pixel(const PixelBuffer &pixels, std::size_t x, std::size_t y) noexcept
{
    const auto format_info     = pixels.format_info();
    const auto bytes_per_pixel = static_cast<std::size_t>(format_info.bytes_per_pixel);
    const auto row             = pixels.row(y);
    const auto offset          = x * bytes_per_pixel;
    return BackgroundPixel{
        .red   = load_background_sample(row, offset, 0, format_info),
        .green = load_background_sample(row, offset, 1, format_info),
        .blue  = load_background_sample(row, offset, 2, format_info),
        .alpha = format_info.has_alpha ? load_background_sample(row, offset, 3, format_info)
                                       : static_cast<std::uint16_t>(
                                             format_info.bits_per_channel == 16 ? 65535U : 255U),
    };
}

void write_background_pixel(PixelBuffer    &pixels,
                            std::size_t     x,
                            std::size_t     y,
                            BackgroundPixel pixel) noexcept
{
    const auto format_info     = pixels.format_info();
    const auto bytes_per_pixel = static_cast<std::size_t>(format_info.bytes_per_pixel);
    const auto row             = pixels.row(y);
    const auto offset          = x * bytes_per_pixel;
    const auto maximum = format_info.bits_per_channel == 16 ? static_cast<std::uint32_t>(65535U)
                                                            : static_cast<std::uint32_t>(255U);
    const auto clamp   = [maximum](std::uint16_t value) {
        return static_cast<std::uint16_t>(std::min<std::uint32_t>(value, maximum));
    };

    store_background_sample(row, offset, 0, format_info, clamp(pixel.red));
    store_background_sample(row, offset, 1, format_info, clamp(pixel.green));
    store_background_sample(row, offset, 2, format_info, clamp(pixel.blue));
    if (format_info.has_alpha) {
        store_background_sample(row, offset, 3, format_info, clamp(pixel.alpha));
    }
}

[[nodiscard]] double
rounded_photo_distance(double x, double y, double width, double height, double radius) noexcept
{
    const auto qx = std::abs(x - width / 2.0) - (width / 2.0 - radius);
    const auto qy = std::abs(y - height / 2.0) - (height / 2.0 - radius);
    const auto dx = std::max(qx, 0.0);
    const auto dy = std::max(qy, 0.0);
    return std::sqrt(dx * dx + dy * dy) + std::min(std::max(qx, qy), 0.0) - radius;
}

struct PhotoAxisSamples {
    std::size_t first;
    std::size_t last;
    double      begin;
    double      end;
    bool        area;

    [[nodiscard]] double weight(std::size_t index) const noexcept
    {
        if (area) {
            return std::max(0.0,
                            std::min(end, static_cast<double>(index + 1))
                                - std::max(begin, static_cast<double>(index)))
                   / (end - begin);
        }
        if (first == last) {
            return 1.0;
        }
        const auto fraction = begin - static_cast<double>(first);
        return index == first ? 1.0 - fraction : fraction;
    }
};

[[nodiscard]] PhotoAxisSamples photo_axis_samples(std::size_t destination_index,
                                                  double      crop_begin,
                                                  double      crop_end,
                                                  std::size_t min_idx,
                                                  std::size_t max_idx,
                                                  std::size_t target_size) noexcept
{
    const auto crop_length = crop_end - crop_begin;
    const auto scale       = crop_length / static_cast<double>(target_size);
    if (crop_length > static_cast<double>(target_size)) {
        const auto begin = crop_begin + static_cast<double>(destination_index) * scale;
        const auto end =
            std::min(crop_begin + static_cast<double>(destination_index + 1) * scale, crop_end);
        const auto first = static_cast<std::size_t>(std::clamp<std::int64_t>(
            static_cast<std::int64_t>(std::floor(begin)),
            static_cast<std::int64_t>(min_idx),
            static_cast<std::int64_t>(max_idx)));
        const auto last  = static_cast<std::size_t>(std::clamp<std::int64_t>(
            static_cast<std::int64_t>(std::ceil(end)) - 1,
            static_cast<std::int64_t>(first),
            static_cast<std::int64_t>(max_idx)));
        return PhotoAxisSamples{
            .first = first,
            .last  = last,
            .begin = begin,
            .end   = end,
            .area  = true,
        };
    }
    // Clamp the coordinate within the crop index bounds so enlargement extends
    // the cropped edge pixel rather than bleeding across the crop boundary.
    const auto coordinate =
        std::clamp(crop_begin + (static_cast<double>(destination_index) + 0.5) * scale - 0.5,
                   static_cast<double>(min_idx),
                   static_cast<double>(max_idx));
    const auto first = static_cast<std::size_t>(std::floor(coordinate));
    return PhotoAxisSamples{
        .first = first,
        .last  = std::min(first + 1, max_idx),
        .begin = coordinate,
        .end   = coordinate,
        .area  = false,
    };
}

[[nodiscard]] PhotoAxisSamples photo_axis_samples(std::size_t destination_index,
                                                  std::size_t source_size,
                                                  std::size_t target_size) noexcept
{
    return photo_axis_samples(destination_index,
                              0.0,
                              static_cast<double>(source_size),
                              0,
                              source_size - 1,
                              target_size);
}

template <typename Sample>
void prepare_same_size_rounded_rgb_photo(const PixelBuffer &source,
                                         PixelBuffer       &target,
                                         std::size_t        source_x,
                                         std::size_t        source_y,
                                         double             radius) noexcept
{
    constexpr auto rgb_bytes    = 3 * sizeof(Sample);
    constexpr auto rgba_bytes   = 4 * sizeof(Sample);
    constexpr auto opaque_alpha = std::numeric_limits<Sample>::max();
    for (std::size_t y = 0; y < target.height(); ++y) {
        const auto source_row = source.row(source_y + y);
        auto       target_row = target.row(y);
        for (std::size_t x = 0; x < target.width(); ++x) {
            auto *destination = target_row.data() + x * rgba_bytes;
            std::memcpy(destination, source_row.data() + (source_x + x) * rgb_bytes, rgb_bytes);
            std::memcpy(destination + rgb_bytes, &opaque_alpha, sizeof(Sample));
        }
    }

    // The antialiased boundary can extend beyond the geometric corner radius.
    // Clamp before conversion, then merge overlapping corner windows for tiny images.
    const auto corner_extent     = std::ceil(radius) + 1.0;
    const auto corner_width      = corner_extent >= static_cast<double>(target.width())
                                       ? target.width()
                                       : static_cast<std::size_t>(corner_extent);
    const auto corner_height     = corner_extent >= static_cast<double>(target.height())
                                       ? target.height()
                                       : static_cast<std::size_t>(corner_extent);
    const auto right_start       = std::max(corner_width, target.width() - corner_width);
    const auto bottom_start      = std::max(corner_height, target.height() - corner_height);
    const auto update_corner_row = [&](std::size_t y) {
        auto       row          = target.row(y);
        const auto update_alpha = [&](std::size_t x) {
            const auto coverage =
                std::clamp(0.5
                               - rounded_photo_distance(static_cast<double>(x) + 0.5,
                                                        static_cast<double>(y) + 0.5,
                                                        static_cast<double>(target.width()),
                                                        static_cast<double>(target.height()),
                                                        radius),
                           0.0,
                           1.0);
            const auto alpha = static_cast<Sample>(
                std::clamp(std::round(static_cast<double>(opaque_alpha) * coverage),
                           0.0,
                           static_cast<double>(opaque_alpha)));
            std::memcpy(row.data() + x * rgba_bytes + rgb_bytes, &alpha, sizeof(Sample));
        };
        for (std::size_t x = 0; x < corner_width; ++x) {
            update_alpha(x);
        }
        for (std::size_t x = right_start; x < target.width(); ++x) {
            update_alpha(x);
        }
    };
    for (std::size_t y = 0; y < corner_height; ++y) {
        update_corner_row(y);
    }
    for (std::size_t y = bottom_start; y < target.height(); ++y) {
        update_corner_row(y);
    }
}

template <typename Sample>
void prepare_same_size_rounded_rgba_photo(const PixelBuffer &source,
                                          PixelBuffer       &target,
                                          std::size_t        source_x,
                                          std::size_t        source_y,
                                          double             radius) noexcept
{
    constexpr auto rgb_bytes    = 3 * sizeof(Sample);
    constexpr auto rgba_bytes   = 4 * sizeof(Sample);
    constexpr auto opaque_alpha = std::numeric_limits<Sample>::max();
    const auto     row_bytes    = target.width() * rgba_bytes;
    const auto     src_offset   = source_x * rgba_bytes;
    for (std::size_t y = 0; y < target.height(); ++y) {
        const auto source_row = source.row(source_y + y);
        auto       target_row = target.row(y);
        std::memcpy(target_row.data(), source_row.data() + src_offset, row_bytes);
    }

    const auto corner_extent     = std::ceil(radius) + 1.0;
    const auto corner_width      = corner_extent >= static_cast<double>(target.width())
                                       ? target.width()
                                       : static_cast<std::size_t>(corner_extent);
    const auto corner_height     = corner_extent >= static_cast<double>(target.height())
                                       ? target.height()
                                       : static_cast<std::size_t>(corner_extent);
    const auto right_start       = std::max(corner_width, target.width() - corner_width);
    const auto bottom_start      = std::max(corner_height, target.height() - corner_height);
    const auto update_corner_row = [&](std::size_t y) {
        auto       row          = target.row(y);
        const auto update_alpha = [&](std::size_t x) {
            const auto coverage =
                std::clamp(0.5
                               - rounded_photo_distance(static_cast<double>(x) + 0.5,
                                                        static_cast<double>(y) + 0.5,
                                                        static_cast<double>(target.width()),
                                                        static_cast<double>(target.height()),
                                                        radius),
                           0.0,
                           1.0);
            Sample original_alpha = 0;
            std::memcpy(&original_alpha, row.data() + x * rgba_bytes + rgb_bytes, sizeof(Sample));
            const auto alpha = static_cast<Sample>(
                std::clamp(std::round(static_cast<double>(original_alpha) * coverage),
                           0.0,
                           static_cast<double>(opaque_alpha)));
            std::memcpy(row.data() + x * rgba_bytes + rgb_bytes, &alpha, sizeof(Sample));
        };
        for (std::size_t x = 0; x < corner_width; ++x) {
            update_alpha(x);
        }
        for (std::size_t x = right_start; x < target.width(); ++x) {
            update_alpha(x);
        }
    };
    for (std::size_t y = 0; y < corner_height; ++y) {
        update_corner_row(y);
    }
    for (std::size_t y = bottom_start; y < target.height(); ++y) {
        update_corner_row(y);
    }
}

[[nodiscard]] DecodedImage prepare_photo_layer(const DecodedImage    &source,
                                               const PixelRect       &bounds,
                                               const NativePhotoPlan &photo,
                                               const CropWindow      &crop_window)
{
    const auto &pixels        = source.pixels();
    const auto  source_format = pixels.format_info();
    const auto  needs_alpha   = source_format.has_alpha || photo.corner_radius_px > 0.0;
    const auto  target_format =
        needs_alpha
             ? (source_format.bits_per_channel == 16 ? PixelFormat::Rgba16 : PixelFormat::Rgba8)
             : pixels.format();
    PixelBuffer target(bounds.width, bounds.height, target_format);

    const auto exact_crop =
        try_exact_integer_crop(pixels, crop_window, target.width(), target.height());
    if (exact_crop.has_value()) {
        if (!source_format.has_alpha && photo.corner_radius_px > 0.0) {
            if (source_format.bits_per_channel == 16) {
                prepare_same_size_rounded_rgb_photo<std::uint16_t>(
                    pixels, target, exact_crop->x, exact_crop->y, photo.corner_radius_px);
            } else {
                prepare_same_size_rounded_rgb_photo<std::uint8_t>(
                    pixels, target, exact_crop->x, exact_crop->y, photo.corner_radius_px);
            }
            return DecodedImage(std::move(target), source.source_format(), source.color_profile());
        }

        if (source_format.has_alpha && photo.corner_radius_px <= 0.0) {
            const auto bytes_per_pixel = static_cast<std::size_t>(source_format.bytes_per_pixel);
            const auto row_bytes       = target.width() * bytes_per_pixel;
            const auto src_offset      = exact_crop->x * bytes_per_pixel;
            for (std::size_t y = 0; y < target.height(); ++y) {
                const auto source_row = pixels.row(exact_crop->y + y);
                auto       target_row = target.row(y);
                std::memcpy(target_row.data(), source_row.data() + src_offset, row_bytes);
            }
            return DecodedImage(std::move(target), source.source_format(), source.color_profile());
        }

        if (source_format.has_alpha && photo.corner_radius_px > 0.0) {
            if (source_format.bits_per_channel == 16) {
                prepare_same_size_rounded_rgba_photo<std::uint16_t>(
                    pixels, target, exact_crop->x, exact_crop->y, photo.corner_radius_px);
            } else {
                prepare_same_size_rounded_rgba_photo<std::uint8_t>(
                    pixels, target, exact_crop->x, exact_crop->y, photo.corner_radius_px);
            }
            return DecodedImage(std::move(target), source.source_format(), source.color_profile());
        }
    }

    const auto maximum  = source_format.bits_per_channel == 16 ? 65535.0 : 255.0;
    const auto quantize = [maximum](double value) {
        return static_cast<std::uint16_t>(std::clamp(std::round(value), 0.0, maximum));
    };
    for (std::size_t y = 0; y < target.height(); ++y) {
        const auto ys = photo_axis_samples(y,
                                           crop_window.begin_y,
                                           crop_window.end_y,
                                           crop_window.min_y,
                                           crop_window.max_y,
                                           target.height());
        for (std::size_t x = 0; x < target.width(); ++x) {
            const auto xs = photo_axis_samples(x,
                                               crop_window.begin_x,
                                               crop_window.end_x,
                                               crop_window.min_x,
                                               crop_window.max_x,
                                               target.width());
            double                alpha = 0.0;
            std::array<double, 3> premultiplied{};
            for (auto source_y = ys.first; source_y <= ys.last; ++source_y) {
                const auto y_weight = ys.weight(source_y);
                for (auto source_x = xs.first; source_x <= xs.last; ++source_x) {
                    const auto sample         = read_background_pixel(pixels, source_x, source_y);
                    const auto weight         = y_weight * xs.weight(source_x);
                    const auto weighted_alpha = static_cast<double>(sample.alpha) * weight;
                    alpha += weighted_alpha;
                    premultiplied[0] += sample.red * weighted_alpha / maximum;
                    premultiplied[1] += sample.green * weighted_alpha / maximum;
                    premultiplied[2] += sample.blue * weighted_alpha / maximum;
                }
            }
            auto coverage = 1.0;
            if (photo.corner_radius_px > 0.0) {
                coverage = std::clamp(0.5
                                          - rounded_photo_distance(static_cast<double>(x) + 0.5,
                                                                   static_cast<double>(y) + 0.5,
                                                                   bounds.width,
                                                                   bounds.height,
                                                                   photo.corner_radius_px),
                                      0.0,
                                      1.0);
            }
            const auto unpremultiply = alpha > 0.0 ? maximum / alpha : 0.0;
            write_background_pixel(target,
                                   x,
                                   y,
                                   BackgroundPixel{
                                       .red   = quantize(premultiplied[0] * unpremultiply),
                                       .green = quantize(premultiplied[1] * unpremultiply),
                                       .blue  = quantize(premultiplied[2] * unpremultiply),
                                       .alpha = quantize(alpha * coverage),
                                   });
        }
    }
    return DecodedImage(std::move(target), source.source_format(), source.color_profile());
}

struct BackgroundCoverTransform {
    double scale         = 1.0;
    double source_crop_x = 0.0;
    double source_crop_y = 0.0;
};

// This is separate from the blur scratch budget: optional sampling plans must
// never make a render fail or grow in proportion to the full canvas area.
constexpr std::size_t kBackgroundSamplingPlanBudgetBytes = 256U * 1024U;

struct BackgroundCoverAxisSamples {
    std::size_t first;
    std::size_t last;
    double      weight;
};

[[nodiscard]] BackgroundCoverAxisSamples
background_cover_axis_samples(std::size_t destination_index,
                              std::size_t min_idx,
                              std::size_t max_idx,
                              double      scale,
                              double      source_crop) noexcept
{
    const auto coordinate =
        std::clamp(((static_cast<double>(destination_index) + 0.5) / scale) + source_crop - 0.5,
                   static_cast<double>(min_idx),
                   static_cast<double>(max_idx));
    const auto first = static_cast<std::size_t>(std::floor(coordinate));
    return BackgroundCoverAxisSamples{
        .first  = first,
        .last   = std::min(first + 1, max_idx),
        .weight = coordinate - static_cast<double>(first),
    };
}

[[nodiscard]] std::optional<std::vector<BackgroundCoverAxisSamples>>
try_background_cover_columns(std::size_t                     min_x,
                             std::size_t                     max_x,
                             std::size_t                     destination_width,
                             const BackgroundCoverTransform &transform) noexcept
{
    if (destination_width
        > kBackgroundSamplingPlanBudgetBytes / sizeof(BackgroundCoverAxisSamples)) {
        return std::nullopt;
    }
    try {
        std::vector<BackgroundCoverAxisSamples> columns(destination_width);
        for (std::size_t x = 0; x < destination_width; ++x) {
            columns[x] = background_cover_axis_samples(
                x, min_x, max_x, transform.scale, transform.source_crop_x);
        }
        return columns;
    } catch (const std::bad_alloc &) {
        return std::nullopt;
    }
}

[[nodiscard]] BackgroundCoverTransform
make_background_cover_transform(const CropWindow &crop,
                                double            destination_width,
                                double            destination_height) noexcept
{
    const auto crop_w = crop.width();
    const auto crop_h = crop.height();
    const auto scale =
        std::max(destination_width / crop_w, destination_height / crop_h);
    const auto scaled_width  = crop_w * scale;
    const auto scaled_height = crop_h * scale;
    return BackgroundCoverTransform{
        .scale         = scale,
        .source_crop_x = crop.begin_x + (scaled_width - destination_width) / (2.0 * scale),
        .source_crop_y = crop.begin_y + (scaled_height - destination_height) / (2.0 * scale),
    };
}

[[nodiscard]] std::uint16_t quantize_background_sample(double value, double maximum) noexcept
{
    return static_cast<std::uint16_t>(std::clamp(std::round(value), 0.0, maximum));
}

[[nodiscard]] BackgroundPixel
read_cover_background_pixel(const PixelBuffer                &source,
                            const BackgroundPixel            &fallback,
                            const BackgroundCoverAxisSamples &xs,
                            const BackgroundCoverAxisSamples &ys) noexcept
{
    const auto format_info  = source.format_info();
    const auto maximum      = format_info.bits_per_channel == 16 ? 65535.0 : 255.0;
    const auto x_weight     = xs.weight;
    const auto y_weight     = ys.weight;
    const auto top_left     = read_background_pixel(source, xs.first, ys.first);
    const auto top_right    = read_background_pixel(source, xs.last, ys.first);
    const auto bottom_left  = read_background_pixel(source, xs.first, ys.last);
    const auto bottom_right = read_background_pixel(source, xs.last, ys.last);
    const auto interpolate  = [x_weight, y_weight](double top_left_value,
                                                  double top_right_value,
                                                  double bottom_left_value,
                                                  double bottom_right_value) {
        const auto top    = top_left_value + (top_right_value - top_left_value) * x_weight;
        const auto bottom = bottom_left_value + (bottom_right_value - bottom_left_value) * x_weight;
        return top + (bottom - top) * y_weight;
    };

    const auto alpha = format_info.has_alpha ? interpolate(static_cast<double>(top_left.alpha),
                                                           static_cast<double>(top_right.alpha),
                                                           static_cast<double>(bottom_left.alpha),
                                                           static_cast<double>(bottom_right.alpha))
                                             : maximum;
    if (format_info.has_alpha && alpha <= std::numeric_limits<double>::epsilon()) {
        return fallback;
    }

    const auto interpolate_channel = [&, alpha](std::uint16_t BackgroundPixel::*channel) {
        if (!format_info.has_alpha) {
            return interpolate(static_cast<double>(top_left.*channel),
                               static_cast<double>(top_right.*channel),
                               static_cast<double>(bottom_left.*channel),
                               static_cast<double>(bottom_right.*channel));
        }

        return interpolate(
                   static_cast<double>(top_left.*channel) * static_cast<double>(top_left.alpha),
                   static_cast<double>(top_right.*channel) * static_cast<double>(top_right.alpha),
                   static_cast<double>(bottom_left.*channel)
                       * static_cast<double>(bottom_left.alpha),
                   static_cast<double>(bottom_right.*channel)
                       * static_cast<double>(bottom_right.alpha))
               / alpha;
    };

    const auto composite_channel = [&, alpha](std::uint16_t BackgroundPixel::*channel) {
        const auto sampled = interpolate_channel(channel);
        if (!format_info.has_alpha) {
            return sampled;
        }

        const auto source_alpha   = alpha / maximum;
        const auto fallback_value = static_cast<double>(fallback.*channel);
        return sampled * source_alpha + fallback_value * (1.0 - source_alpha);
    };

    return BackgroundPixel{
        .red   = quantize_background_sample(composite_channel(&BackgroundPixel::red), maximum),
        .green = quantize_background_sample(composite_channel(&BackgroundPixel::green), maximum),
        .blue  = quantize_background_sample(composite_channel(&BackgroundPixel::blue), maximum),
        .alpha = format_info.has_alpha ? static_cast<std::uint16_t>(maximum)
                                       : quantize_background_sample(alpha, maximum),
    };
}

[[nodiscard]] BackgroundPixel read_cover_background_pixel(const PixelBuffer              &source,
                                                          const CropWindow               &crop,
                                                          const BackgroundCoverTransform &transform,
                                                          const BackgroundPixel          &fallback,
                                                          std::size_t                     x,
                                                          std::size_t y) noexcept
{
    return read_cover_background_pixel(
        source,
        fallback,
        background_cover_axis_samples(x, crop.min_x, crop.max_x, transform.scale, transform.source_crop_x),
        background_cover_axis_samples(
            y, crop.min_y, crop.max_y, transform.scale, transform.source_crop_y));
}

[[nodiscard]] BackgroundPixel make_opaque_background_fallback(PixelFormatInfo format_info) noexcept
{
    const auto maximum = format_info.bits_per_channel == 16 ? static_cast<std::uint16_t>(65535U)
                                                            : static_cast<std::uint16_t>(255U);
    return BackgroundPixel{
        .red   = maximum,
        .green = maximum,
        .blue  = maximum,
        .alpha = maximum,
    };
}

[[nodiscard]] ImageResult<void> fill_sampled_background(DecodedImage       &destination,
                                                        const DecodedImage &source,
                                                        const CropWindow   &crop)
{
    const auto &source_pixels      = source.pixels();
    auto       &destination_pixels = destination.pixels();
    if (source_pixels.format() != destination_pixels.format()) {
        return make_void_failure(
            ImageErrorCode::InvalidInput,
            "Image Background sampling requires matching source and destination pixel formats.");
    }

    const auto transform = make_background_cover_transform(
        crop,
        static_cast<double>(destination_pixels.width()),
        static_cast<double>(destination_pixels.height()));
    const auto fallback  = make_opaque_background_fallback(source_pixels.format_info());

    if (const auto columns = try_background_cover_columns(
            crop.min_x, crop.max_x, destination_pixels.width(), transform)) {
        for (std::size_t y = 0; y < destination_pixels.height(); ++y) {
            const auto ys = background_cover_axis_samples(
                y, crop.min_y, crop.max_y, transform.scale, transform.source_crop_y);
            for (std::size_t x = 0; x < destination_pixels.width(); ++x) {
                write_background_pixel(
                    destination_pixels,
                    x,
                    y,
                    read_cover_background_pixel(source_pixels, fallback, (*columns)[x], ys));
            }
        }
        return ImageResult<void>::success();
    }

    // Keep the scalar path available when the optional plan cannot fit or be
    // allocated. Sampling, interpolation and quantization are identical.
    for (std::size_t y = 0; y < destination_pixels.height(); ++y) {
        for (std::size_t x = 0; x < destination_pixels.width(); ++x) {
            write_background_pixel(
                destination_pixels,
                x,
                y,
                read_cover_background_pixel(source_pixels, crop, transform, fallback, x, y));
        }
    }

    return ImageResult<void>::success();
}

[[nodiscard]] double background_blur_sigma(double intensity, PixelSize canvas_size) noexcept
{
    const auto short_edge = static_cast<double>(std::min(canvas_size.width, canvas_size.height));
    // Match the approximate variance of the former box kernel so saved slider
    // values remain useful. Positive blur has a half-pixel minimum on tiny images.
    return std::max(0.5,
                    short_edge * kMaxBackgroundBlurRatio * std::clamp(intensity, 0.0, 1.0)
                        / std::sqrt(3.0));
}

[[nodiscard]] std::size_t reflected_background_index(std::int64_t index,
                                                     std::size_t  length) noexcept
{
    if (length <= 1) {
        return 0;
    }
    // Reflect-101: do not repeat the endpoint. This keeps the full kernel at
    // the canvas edge without introducing black/transparent padding.
    const auto period = 2 * (static_cast<std::int64_t>(length) - 1);
    index %= period;
    if (index < 0) {
        index += period;
    }
    return static_cast<std::size_t>(index < static_cast<std::int64_t>(length) ? index
                                                                              : period - index);
}

[[nodiscard]] std::vector<double> background_gaussian_kernel(double sigma)
{
    const auto          radius = static_cast<std::size_t>(std::ceil(3.0 * sigma));
    std::vector<double> kernel(radius + 1);
    double              total = 0.0;
    for (std::size_t offset = 0; offset <= radius; ++offset) {
        const auto distance = static_cast<double>(offset) / sigma;
        kernel[offset]      = std::exp(-0.5 * distance * distance);
        total += kernel[offset] * (offset == 0 ? 1.0 : 2.0);
    }
    for (auto &weight : kernel) {
        weight /= total;
    }
    return kernel;
}

void gaussian_background_pass(PixelBuffer                  &pixels,
                              const std::vector<double>    &kernel,
                              bool                          horizontal,
                              std::vector<BackgroundPixel> &work)
{
    const auto length     = horizontal ? pixels.width() : pixels.height();
    const auto line_count = horizontal ? pixels.height() : pixels.width();
    if (length <= 1) {
        return;
    }
    const auto radius  = kernel.size() - 1;
    const auto maximum = pixels.format_info().bits_per_channel == 16 ? 65535.0 : 255.0;
    for (std::size_t line = 0; line < line_count; ++line) {
        // Copy the entire source line before writing in place. The reflected
        // halo is filled once per line, outside the convolution's inner loop.
        for (std::size_t index = 0; index < length; ++index) {
            work[radius + index] =
                read_background_pixel(pixels, horizontal ? index : line, horizontal ? line : index);
        }
        for (std::size_t index = 0; index < radius; ++index) {
            work[index] = work[radius
                               + reflected_background_index(static_cast<std::int64_t>(index)
                                                                - static_cast<std::int64_t>(radius),
                                                            length)];
            work[radius + length + index] =
                work[radius
                     + reflected_background_index(static_cast<std::int64_t>(length + index),
                                                  length)];
        }
        for (std::size_t index = 0; index < length; ++index) {
            const auto center = index + radius;
            double     red    = work[center].red * kernel[0];
            double     green  = work[center].green * kernel[0];
            double     blue   = work[center].blue * kernel[0];
            for (std::size_t offset = 1; offset <= radius; ++offset) {
                const auto &left  = work[center - offset];
                const auto &right = work[center + offset];
                red += (static_cast<double>(left.red) + right.red) * kernel[offset];
                green += (static_cast<double>(left.green) + right.green) * kernel[offset];
                blue += (static_cast<double>(left.blue) + right.blue) * kernel[offset];
            }
            // Cover sampling has already composited transparency over the
            // opaque fallback. Retain channel depth instead of reducing to RGB8.
            write_background_pixel(pixels,
                                   horizontal ? index : line,
                                   horizontal ? line : index,
                                   BackgroundPixel{
                                       .red   = quantize_background_sample(red, maximum),
                                       .green = quantize_background_sample(green, maximum),
                                       .blue  = quantize_background_sample(blue, maximum),
                                       .alpha = static_cast<std::uint16_t>(maximum),
                                   });
        }
    }
}

struct BackgroundResampleColumn {
    PhotoAxisSamples samples;
    std::size_t      weight_offset;
};

struct BackgroundResamplePlan {
    std::vector<BackgroundResampleColumn> columns;
    std::vector<double>                   weights;
};

[[nodiscard]] std::optional<BackgroundResamplePlan>
try_background_resample_columns(std::size_t source_width, std::size_t destination_width) noexcept
{
    if (destination_width > kBackgroundSamplingPlanBudgetBytes / sizeof(BackgroundResampleColumn)) {
        return std::nullopt;
    }
    const auto maximum_weights =
        (kBackgroundSamplingPlanBudgetBytes - destination_width * sizeof(BackgroundResampleColumn))
        / sizeof(double);
    try {
        BackgroundResamplePlan plan;
        plan.columns.resize(destination_width);
        std::size_t weight_count = 0;
        for (std::size_t x = 0; x < destination_width; ++x) {
            const auto samples = photo_axis_samples(x, source_width, destination_width);
            const auto count   = samples.last - samples.first + 1;
            if (count > maximum_weights - weight_count) {
                return std::nullopt;
            }
            plan.columns[x] = BackgroundResampleColumn{samples, weight_count};
            weight_count += count;
        }
        plan.weights.resize(weight_count);
        for (const auto &column : plan.columns) {
            const auto &samples = column.samples;
            for (auto source_x = samples.first; source_x <= samples.last; ++source_x) {
                plan.weights[column.weight_offset + source_x - samples.first] =
                    samples.weight(source_x);
            }
        }
        return plan;
    } catch (const std::bad_alloc &) {
        return std::nullopt;
    }
}

[[nodiscard]] std::optional<PixelRect>
opaque_photo_interior(const DecodedImage          &source,
                      const NativeCompositionPlan &composition,
                      const CropWindow            &crop_window) noexcept
{
    if (source.pixels().format_info().has_alpha) {
        return std::nullopt;
    }

    // Called after composition validation. RGB photos without rounded corners
    // are copied over the background, including when resized. Rounded photos
    // use alpha composition; keep the resized case on the full path because
    // its alpha is accumulated from resampling weights.
    const auto &bounds = composition.layout.image_bounds;
    const auto  radius = composition.photo.has_value() ? composition.photo->corner_radius_px : 0.0;
    if (radius > 0.0
        && !try_exact_integer_crop(source.pixels(), crop_window, bounds.width, bounds.height)
                .has_value()) {
        return std::nullopt;
    }
    const auto margin = radius > 0.0 ? static_cast<std::uint32_t>(std::ceil(radius)) + 1U : 0U;
    if (margin >= bounds.width || bounds.width - margin <= margin || margin >= bounds.height
        || bounds.height - margin <= margin) {
        return std::nullopt;
    }
    return PixelRect{
        .x      = bounds.x + static_cast<std::int64_t>(margin),
        .y      = bounds.y + static_cast<std::int64_t>(margin),
        .width  = bounds.width - 2U * margin,
        .height = bounds.height - 2U * margin,
    };
}

void resample_opaque_background(PixelBuffer       &destination,
                                const PixelBuffer &source,
                                const PixelRect   *opaque_photo_region = nullptr)
{
    const auto maximum = source.format_info().bits_per_channel == 16 ? 65535.0 : 255.0;
    const auto columns = try_background_resample_columns(source.width(), destination.width());
    for (std::size_t y = 0; y < destination.height(); ++y) {
        const auto ys          = photo_axis_samples(y, source.height(), destination.height());
        const auto write_range = [&](std::size_t first_x, std::size_t last_x) {
            for (auto x = first_x; x < last_x; ++x) {
                const auto xs    = columns.has_value()
                                       ? columns->columns[x].samples
                                       : photo_axis_samples(x, source.width(), destination.width());
                double     red   = 0.0;
                double     green = 0.0;
                double     blue  = 0.0;
                for (auto source_y = ys.first; source_y <= ys.last; ++source_y) {
                    const auto y_weight = ys.weight(source_y);
                    for (auto source_x = xs.first; source_x <= xs.last; ++source_x) {
                        const auto sample = read_background_pixel(source, source_x, source_y);
                        const auto x_weight =
                            columns.has_value() ? columns->weights[columns->columns[x].weight_offset
                                                                   + source_x - xs.first]
                                                : xs.weight(source_x);
                        const auto weight = y_weight * x_weight;
                        red += sample.red * weight;
                        green += sample.green * weight;
                        blue += sample.blue * weight;
                    }
                }
                write_background_pixel(destination,
                                       x,
                                       y,
                                       BackgroundPixel{
                                           .red   = quantize_background_sample(red, maximum),
                                           .green = quantize_background_sample(green, maximum),
                                           .blue  = quantize_background_sample(blue, maximum),
                                           .alpha = static_cast<std::uint16_t>(maximum),
                                       });
            }
        };
        if (opaque_photo_region != nullptr && y >= static_cast<std::size_t>(opaque_photo_region->y)
            && y - static_cast<std::size_t>(opaque_photo_region->y) < opaque_photo_region->height) {
            write_range(0, static_cast<std::size_t>(opaque_photo_region->x));
            write_range(static_cast<std::size_t>(opaque_photo_region->x)
                            + opaque_photo_region->width,
                        destination.width());
        } else {
            write_range(0, destination.width());
        }
    }
}

[[nodiscard]] ImageResult<void> blur_background(DecodedImage            &destination,
                                                PixelSize                canvas_size,
                                                double                   intensity,
                                                const PixelRect         *opaque_photo_region,
                                                RasterFrameRenderTiming *timing)
{
    if (intensity <= std::numeric_limits<double>::epsilon()) {
        return ImageResult<void>::success();
    }

    const auto       width             = destination.pixels().width();
    const auto       height            = destination.pixels().height();
    const auto       sigma             = background_blur_sigma(intensity, canvas_size);
    constexpr double working_long_edge = 512.0;
    const auto       scale =
        std::min(1.0, working_long_edge / static_cast<double>(std::max(width, height)));
    auto work_width = std::max<std::size_t>(1, static_cast<std::size_t>(std::round(width * scale)));
    auto work_height =
        std::max<std::size_t>(1, static_cast<std::size_t>(std::round(height * scale)));
    // At low strengths, downsampling would remove more detail than Gaussian
    // blur itself. In that case convolve full-size lines with bounded scratch.
    const auto reduced = scale < 1.0
                         && sigma
                                    * std::min(static_cast<double>(work_width) / width,
                                               static_cast<double>(work_height) / height)
                                >= 2.0;
    if (!reduced) {
        work_width  = width;
        work_height = height;
    }
    const auto sigma_x          = sigma * static_cast<double>(work_width) / width;
    const auto sigma_y          = sigma * static_cast<double>(work_height) / height;
    const auto radius_x         = static_cast<std::size_t>(std::ceil(3.0 * sigma_x));
    const auto radius_y         = static_cast<std::size_t>(std::ceil(3.0 * sigma_y));
    const auto work_buffer_size = std::max(work_width + 2 * radius_x, work_height + 2 * radius_y);
    const auto reduced_bytes =
        reduced ? work_width * work_height * destination.pixels().format_info().bytes_per_pixel : 0;
    const auto kernel_bytes = (radius_x + radius_y + 2) * sizeof(double);
    if (work_buffer_size > kBackgroundWorkBufferBudgetBytes / sizeof(BackgroundPixel)
        || work_buffer_size * sizeof(BackgroundPixel) + reduced_bytes + kernel_bytes
               > kBackgroundWorkBufferBudgetBytes) {
        return make_void_failure(ImageErrorCode::CompositeFailed,
                                 "Image Background blur exceeds its bounded work-buffer budget.");
    }

    try {
        BackgroundBlurScratch         current_scratch;
        std::vector<BackgroundPixel> *work_buffer = nullptr;
        auto                         &retained    = retained_background_blur_scratch();
        if (work_buffer_size <= kBackgroundScratchRetentionCapBytes / sizeof(BackgroundPixel)) {
            if (retained.capacity_bytes() > kBackgroundScratchRetentionCapBytes) {
                retained.release();
            }
            retained.resize(work_buffer_size);
            work_buffer = &retained.work_buffer;
        } else {
            retained.release();
            current_scratch.resize(work_buffer_size);
            work_buffer = &current_scratch.work_buffer;
        }
        const auto  horizontal_kernel = background_gaussian_kernel(sigma_x);
        const auto  vertical_kernel   = background_gaussian_kernel(sigma_y);
        PixelBuffer reduced_pixels;
        auto       *pixels = &destination.pixels();
        if (reduced) {
            const auto started = timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
            reduced_pixels     = PixelBuffer(work_width, work_height, pixels->format());
            resample_opaque_background(reduced_pixels, *pixels);
            pixels = &reduced_pixels;
            if (timing != nullptr) {
                timing->background_downsample_microseconds = elapsed_microseconds(started);
            }
        }
        const auto horizontal_started =
            timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
        gaussian_background_pass(*pixels, horizontal_kernel, true, *work_buffer);
        if (timing != nullptr) {
            timing->background_gaussian_horizontal_microseconds =
                elapsed_microseconds(horizontal_started);
        }
        const auto vertical_started =
            timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
        gaussian_background_pass(*pixels, vertical_kernel, false, *work_buffer);
        if (timing != nullptr) {
            timing->background_gaussian_vertical_microseconds =
                elapsed_microseconds(vertical_started);
        }
        if (reduced) {
            // Upsample directly into the existing canvas; no second full-size
            // raster allocation is needed. The foreground is drawn afterwards.
            const auto started = timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
            // Keep full Cover/downsample/convolution inputs and their halos.
            // Only omit final writes that the opaque photo will replace; the
            // existing initialized Cover pixels remain until photo placement.
            resample_opaque_background(destination.pixels(), reduced_pixels, opaque_photo_region);
            if (timing != nullptr) {
                timing->background_upsample_microseconds = elapsed_microseconds(started);
            }
        }
        if (retained.capacity_bytes() > kBackgroundScratchRetentionCapBytes) {
            retained.release();
        }
    } catch (const std::bad_alloc &) {
        return make_void_failure(
            ImageErrorCode::CompositeFailed,
            "Image Background blur could not allocate its bounded work buffer.");
    }

    return ImageResult<void>::success();
}

[[nodiscard]] double
distance_to_source(std::size_t x, std::size_t y, const PixelRect &image_bounds) noexcept
{
    const auto left    = static_cast<double>(image_bounds.x);
    const auto top     = static_cast<double>(image_bounds.y);
    const auto right   = left + image_bounds.width - 1.0;
    const auto bottom  = top + image_bounds.height - 1.0;
    const auto point_x = static_cast<double>(x);
    const auto point_y = static_cast<double>(y);
    const auto dx      = point_x < left ? left - point_x : point_x > right ? point_x - right : 0.0;
    const auto dy      = point_y < top ? top - point_y : point_y > bottom ? point_y - bottom : 0.0;
    return std::sqrt(dx * dx + dy * dy);
}

void apply_shadow_to_background_pixel(BackgroundPixel &pixel,
                                      double           opacity,
                                      std::uint32_t    maximum,
                                      bool             has_alpha) noexcept
{
    const auto destination_alpha = has_alpha ? static_cast<double>(pixel.alpha) / maximum : 1.0;
    const auto output_alpha      = opacity + destination_alpha * (1.0 - opacity);
    if (output_alpha <= std::numeric_limits<double>::epsilon()) {
        pixel = {};
        return;
    }

    const auto scale = destination_alpha * (1.0 - opacity) / output_alpha;
    pixel.red        = static_cast<std::uint16_t>(std::clamp(
        std::round(static_cast<double>(pixel.red) * scale), 0.0, static_cast<double>(maximum)));
    pixel.green      = static_cast<std::uint16_t>(std::clamp(
        std::round(static_cast<double>(pixel.green) * scale), 0.0, static_cast<double>(maximum)));
    pixel.blue       = static_cast<std::uint16_t>(std::clamp(
        std::round(static_cast<double>(pixel.blue) * scale), 0.0, static_cast<double>(maximum)));
    if (has_alpha) {
        pixel.alpha = static_cast<std::uint16_t>(
            std::clamp(std::round(output_alpha * maximum), 0.0, static_cast<double>(maximum)));
    }
}

[[nodiscard]] ImageResult<void> render_background_shadow(DecodedImage    &destination,
                                                         const PixelRect &image_bounds,
                                                         double           intensity,
                                                         double           corner_radius = 0.0)
{
    if (intensity <= std::numeric_limits<double>::epsilon()) {
        return ImageResult<void>::success();
    }

    auto      &pixels           = destination.pixels();
    const auto radius           = 6.0 + intensity * 32.0;
    const auto maximum          = pixels.format_info().bits_per_channel == 16 ? 65535U : 255U;
    const auto clamp_coordinate = [](double value, std::size_t limit) noexcept {
        if (value <= 0.0) {
            return std::size_t{0};
        }
        if (value >= static_cast<double>(limit)) {
            return limit;
        }
        return static_cast<std::size_t>(value);
    };
    const auto image_left         = static_cast<double>(image_bounds.x);
    const auto image_top          = static_cast<double>(image_bounds.y);
    const auto image_right        = image_left + static_cast<double>(image_bounds.width);
    const auto image_bottom       = image_top + static_cast<double>(image_bounds.height);
    const auto image_left_pixel   = static_cast<std::size_t>(image_bounds.x);
    const auto image_top_pixel    = static_cast<std::size_t>(image_bounds.y);
    const auto image_right_pixel  = image_left_pixel + image_bounds.width;
    const auto image_bottom_pixel = image_top_pixel + image_bounds.height;
    const auto horizontal_start = clamp_coordinate(std::floor(image_left - radius), pixels.width());
    const auto horizontal_end   = clamp_coordinate(std::ceil(image_right + radius), pixels.width());
    const auto top_start        = clamp_coordinate(std::floor(image_top - radius), pixels.height());
    const auto bottom_end = clamp_coordinate(std::ceil(image_bottom + radius), pixels.height());

    const auto apply_candidate = [&](std::size_t x, std::size_t y) {
        const auto rounded_distance =
            corner_radius > 0.0 ? rounded_photo_distance(static_cast<double>(x) + 0.5 - image_left,
                                                         static_cast<double>(y) + 0.5 - image_top,
                                                         image_bounds.width,
                                                         image_bounds.height,
                                                         corner_radius)
                                : 0.0;
        if (corner_radius > 0.0 ? rounded_distance <= 0.5 : is_source_pixel(x, y, image_bounds)) {
            return;
        }

        const auto distance =
            corner_radius > 0.0 ? rounded_distance + 0.5 : distance_to_source(x, y, image_bounds);
        if (distance >= radius) {
            return;
        }

        const auto opacity = std::clamp(intensity * 0.55 * (1.0 - distance / radius), 0.0, 1.0);
        auto       pixel   = read_background_pixel(pixels, x, y);
        apply_shadow_to_background_pixel(pixel, opacity, maximum, pixels.format_info().has_alpha);
        write_background_pixel(pixels, x, y, pixel);
    };

    // The four bands partition all pixels outside the image rectangle:
    // top/bottom include the corner distance field, while left/right only
    // cover the image's vertical span. Their interiors do not overlap.
    for (std::size_t y = top_start; y < image_top_pixel; ++y) {
        for (std::size_t x = horizontal_start; x < horizontal_end; ++x) {
            apply_candidate(x, y);
        }
    }
    for (std::size_t y = image_bottom_pixel; y < bottom_end; ++y) {
        for (std::size_t x = horizontal_start; x < horizontal_end; ++x) {
            apply_candidate(x, y);
        }
    }
    for (std::size_t y = image_top_pixel; y < image_bottom_pixel; ++y) {
        for (std::size_t x = horizontal_start; x < image_left_pixel; ++x) {
            apply_candidate(x, y);
        }
        for (std::size_t x = image_right_pixel; x < horizontal_end; ++x) {
            apply_candidate(x, y);
        }
    }

    if (corner_radius > 0.0) {
        const auto corner_pixels = static_cast<std::size_t>(std::ceil(corner_radius));
        for (std::size_t y = image_top_pixel; y < image_bottom_pixel; ++y) {
            if (y - image_top_pixel >= corner_pixels && image_bottom_pixel - y > corner_pixels) {
                continue;
            }
            const auto left_end = std::min(image_left_pixel + corner_pixels, image_right_pixel);
            for (auto x = image_left_pixel; x < left_end; ++x) {
                apply_candidate(x, y);
            }
            for (auto x = std::max(left_end, image_right_pixel - corner_pixels);
                 x < image_right_pixel;
                 ++x) {
                apply_candidate(x, y);
            }
        }
    }

    return ImageResult<void>::success();
}

[[nodiscard]] ImageResult<void>
draw_solid_rectangle(DecodedImage &destination, const PixelRect &bounds, SrgbRgbaColor color)
{
    if (bounds.width == 0 || bounds.height == 0) {
        return ImageResult<void>::success();
    }

    return ColorManagedCompositor::fill_srgb_rectangle(destination,
                                                       bounds.x,
                                                       bounds.y,
                                                       static_cast<std::size_t>(bounds.width),
                                                       static_cast<std::size_t>(bounds.height),
                                                       color);
}

[[nodiscard]] SrgbRgbaColor to_srgb_color(NativeArgbColor color) noexcept
{
    return SrgbRgbaColor{
        .red   = color.red,
        .green = color.green,
        .blue  = color.blue,
        .alpha = color.alpha,
    };
}

[[nodiscard]] ImageResult<void> render_structural_side(DecodedImage                &destination,
                                                       const ResolvedFrameSide     &side,
                                                       const NativeCompositionPlan &composition)
{
    if (composition.background.mode == NativeBackgroundMode::Image) {
        // Image mode already populated the entire outer canvas with the
        // continuous Cover background. Drawing the structural side colors
        // here would erase that background from Border and InfoBar regions.
        return ImageResult<void>::success();
    }

    switch (side.type) {
        case FrameSideType::Border:
            return draw_solid_rectangle(destination, side.bounds, *side.color);

        case FrameSideType::InfoBar: {
            const auto *info_bar = find_info_bar(composition, *side.info_bar_id);
            if (!info_bar->background_color.has_value()) {
                return ImageResult<void>::success();
            }

            return draw_solid_rectangle(
                destination, side.bounds, to_srgb_color(*info_bar->background_color));
        }

        case FrameSideType::None:
            return ImageResult<void>::success();

        default:
            return make_void_failure(ImageErrorCode::InvalidInput,
                                     "The composition contains an unsupported frame-side type.");
    }
}

[[nodiscard]] bool contains_raster_items(const NativeInfoBarPlan &info_bar)
{
    return std::any_of(
        info_bar.items.begin(), info_bar.items.end(), [](const NativeInfoBarItem &item) {
            if (std::holds_alternative<NativeTextInfoBarItem>(item)) {
                return true;
            }

            if (std::holds_alternative<NativeLogoInfoBarItem>(item)
                || std::holds_alternative<NativeDividerInfoBarItem>(item)) {
                return true;
            }

            const auto *connector = std::get_if<NativeConnectorInfoBarItem>(&item);
            return connector != nullptr;
        });
}

[[nodiscard]] bool contains_text_raster_items(const NativeInfoBarPlan &info_bar)
{
    return std::any_of(
        info_bar.items.begin(), info_bar.items.end(), [](const NativeInfoBarItem &item) {
            if (std::holds_alternative<NativeTextInfoBarItem>(item)) {
                return true;
            }

            const auto *connector = std::get_if<NativeConnectorInfoBarItem>(&item);
            return connector != nullptr
                   && connector->render_kind == NativeConnectorRenderKind::Glyph;
        });
}

[[nodiscard]] std::vector<const NativeInfoBarPlan *>
find_info_bar_content_targets(const NativeCompositionPlan &composition)
{
    std::vector<const NativeInfoBarPlan *> targets;
    const auto                             append_target = [&composition,
                                &targets](const std::optional<std::string> &info_bar_id) {
        if (!info_bar_id.has_value()) {
            return;
        }

        const auto *info_bar = find_info_bar(composition, *info_bar_id);
        if (info_bar != nullptr) {
            targets.push_back(info_bar);
        }
    };

    const std::array<const ResolvedFrameSide *, 4> structural_sides{
        &composition.layout.top,
        &composition.layout.right,
        &composition.layout.bottom,
        &composition.layout.left,
    };
    for (const auto *side : structural_sides) {
        if (side->type == FrameSideType::InfoBar) {
            append_target(side->info_bar_id);
        }
    }

    for (const auto &overlay : composition.layout.overlays) {
        append_target(overlay.info_bar_id);
    }

    return targets;
}

[[nodiscard]] ImageResult<std::optional<PixelRect>>
clip_primitive_bounds(const NativeContentPixelRect &bounds,
                      const NativeContentPixelRect &clip_bounds,
                      PixelSize                     canvas_size)
{
    std::int64_t bounds_x      = 0;
    std::int64_t bounds_y      = 0;
    std::int64_t bounds_width  = 0;
    std::int64_t bounds_height = 0;
    std::int64_t clip_left     = 0;
    std::int64_t clip_top      = 0;
    std::int64_t clip_right    = 0;
    std::int64_t clip_bottom   = 0;
    if (!try_round_to_int64(bounds.x, bounds_x) || !try_round_to_int64(bounds.y, bounds_y)
        || !try_round_to_int64(bounds.width, bounds_width)
        || !try_round_to_int64(bounds.height, bounds_height)
        || !try_floor_to_int64(clip_bounds.x, clip_left)
        || !try_floor_to_int64(clip_bounds.y, clip_top)
        || !try_ceil_to_int64(clip_bounds.x + clip_bounds.width, clip_right)
        || !try_ceil_to_int64(clip_bounds.y + clip_bounds.height, clip_bottom) || bounds_width <= 0
        || bounds_height <= 0) {
        return ImageResult<std::optional<PixelRect>>::failure(ImageError{
            .code = ImageErrorCode::InvalidInput,
            .message =
                "Primitive Connector bounds cannot be converted to a safe physical rectangle.",
        });
    }

    // 尺寸就近取整后对齐原始浮点矩形中心，确保与外扩裁切口径完全兼容。
    const auto centered_x = bounds.x + (bounds.width - static_cast<double>(bounds_width)) * 0.5;
    const auto centered_y = bounds.y + (bounds.height - static_cast<double>(bounds_height)) * 0.5;
    if (!try_round_to_int64(centered_x, bounds_x) || !try_round_to_int64(centered_y, bounds_y)
        || bounds_x > std::numeric_limits<std::int64_t>::max() - bounds_width
        || bounds_y > std::numeric_limits<std::int64_t>::max() - bounds_height) {
        return ImageResult<std::optional<PixelRect>>::failure(ImageError{
            .code = ImageErrorCode::InvalidInput,
            .message =
                "Primitive Connector bounds cannot be converted to a safe physical rectangle.",
        });
    }

    const auto left   = std::max({bounds_x, clip_left, std::int64_t{0}});
    const auto top    = std::max({bounds_y, clip_top, std::int64_t{0}});
    const auto right  = std::min({
        bounds_x + bounds_width,
        clip_right,
        static_cast<std::int64_t>(canvas_size.width),
    });
    const auto bottom = std::min({
        bounds_y + bounds_height,
        clip_bottom,
        static_cast<std::int64_t>(canvas_size.height),
    });
    if (right <= left || bottom <= top) {
        return ImageResult<std::optional<PixelRect>>::success(std::nullopt);
    }

    return ImageResult<std::optional<PixelRect>>::success(PixelRect{
        .x      = left,
        .y      = top,
        .width  = static_cast<std::uint32_t>(right - left),
        .height = static_cast<std::uint32_t>(bottom - top),
    });
}

[[nodiscard]] ImageResult<void>
render_primitive_connector(DecodedImage &destination, const NativeConnectorInfoBarItem &connector)
{
    const auto clipped = clip_primitive_bounds(
        connector.bounds,
        connector.clip_bounds,
        PixelSize{
            .width  = static_cast<std::uint32_t>(destination.pixels().width()),
            .height = static_cast<std::uint32_t>(destination.pixels().height()),
        });
    if (!clipped.succeeded()) {
        return ImageResult<void>::failure(clipped.error());
    }

    if (!clipped.value().has_value()) {
        return ImageResult<void>::success();
    }

    return draw_solid_rectangle(destination, *clipped.value(), to_srgb_color(connector.color));
}

// Integral of the circle's first quadrant inside [left,right] x [top,bottom].
// Clipping is applied before integration, so even a subpixel clip retains its area.
[[nodiscard]] double
quarter_circle_area(double radius, double left, double top, double right, double bottom)
{
    const auto root = [radius](double value) {
        return radius
               * std::sqrt(std::max(0.0, ((radius - value) / radius) * (1.0 + value / radius)));
    };
    const auto full_end  = std::clamp(root(bottom), left, right);
    const auto curve_end = std::clamp(root(top), full_end, right);
    // Integrate a bounded local chord rather than subtracting two radius-squared
    // primitives, which loses subpixel coverage at large radii (and may overflow).
    const auto chord = [&](double value) {
        return std::clamp(root(value) - top, 0.0, bottom - top);
    };
    const auto integrate = [&](auto &&self,
                               double a,
                               double b,
                               double fa,
                               double fm,
                               double fb,
                               double whole,
                               double tolerance,
                               int    depth) -> double {
        const auto middle = a + (b - a) / 2.0;
        const auto fleft  = chord(a + (middle - a) / 2.0);
        const auto fright = chord(middle + (b - middle) / 2.0);
        const auto first  = (middle - a) * (fa + 4.0 * fleft + fm) / 6.0;
        const auto second = (b - middle) * (fm + 4.0 * fright + fb) / 6.0;
        const auto delta  = first + second - whole;
        if (depth == 0 || std::abs(delta) <= 15.0 * tolerance || middle == a || middle == b) {
            return first + second + delta / 15.0;
        }
        return self(self, a, middle, fa, fleft, fm, first, tolerance / 2.0, depth - 1)
               + self(self, middle, b, fm, fright, fb, second, tolerance / 2.0, depth - 1);
    };
    const auto fa     = chord(full_end);
    const auto fm     = chord(full_end + (curve_end - full_end) / 2.0);
    const auto fb     = chord(curve_end);
    const auto curved = integrate(integrate,
                                  full_end,
                                  curve_end,
                                  fa,
                                  fm,
                                  fb,
                                  (curve_end - full_end) * (fa + 4.0 * fm + fb) / 6.0,
                                  1e-9,
                                  18);
    return std::clamp(
        (full_end - left) * (bottom - top) + curved, 0.0, (right - left) * (bottom - top));
}

[[nodiscard]] double rounded_rectangle_area(double left,
                                            double top,
                                            double right,
                                            double bottom,
                                            double width,
                                            double height,
                                            double radius)
{
    left      = std::clamp(left, 0.0, width);
    right     = std::clamp(right, left, width);
    top       = std::clamp(top, 0.0, height);
    bottom    = std::clamp(bottom, top, height);
    auto area = (right - left) * (bottom - top);
    if (radius <= 0.0 || area <= 0.0) {
        return area;
    }
    for (const auto reflected_x : {false, true}) {
        for (const auto reflected_y : {false, true}) {
            const auto x0 = std::max(0.0, reflected_x ? left - (width - radius) : radius - right);
            const auto x1 =
                std::min(radius, reflected_x ? right - (width - radius) : radius - left);
            const auto y0 = std::max(0.0, reflected_y ? top - (height - radius) : radius - bottom);
            const auto y1 =
                std::min(radius, reflected_y ? bottom - (height - radius) : radius - top);
            if (x1 > x0 && y1 > y0) {
                area -= (x1 - x0) * (y1 - y0) - quarter_circle_area(radius, x0, y0, x1, y1);
            }
        }
    }
    return std::clamp(area, 0.0, 1.0);
}

[[nodiscard]] ImageResult<void> render_rectangle_decoration(DecodedImage &destination,
                                                            const NativeDividerInfoBarItem &item)
{
    const auto &bounds = item.bounds;
    const auto &clip   = item.clip_bounds;
    const auto  left   = std::max({0.0, bounds.x, clip.x});
    const auto  top    = std::max({0.0, bounds.y, clip.y});
    const auto  right  = std::min({static_cast<double>(destination.pixels().width()),
                                   bounds.x + bounds.width,
                                   clip.x + clip.width});
    const auto  bottom = std::min({static_cast<double>(destination.pixels().height()),
                                   bounds.y + bounds.height,
                                   clip.y + clip.height});
    if (right <= left || bottom <= top) {
        return ImageResult<void>::success();
    }
    const auto  x0         = static_cast<std::int64_t>(std::floor(left));
    const auto  y0         = static_cast<std::int64_t>(std::floor(top));
    const auto  width      = static_cast<std::size_t>(std::ceil(right) - static_cast<double>(x0));
    const auto  height     = static_cast<std::size_t>(std::ceil(bottom) - static_cast<double>(y0));
    const auto &decoration = *item.decoration;
    const auto  radius =
        std::min({decoration.corner_radius_px, bounds.width / 2.0, bounds.height / 2.0});
    const auto stroke =
        std::min({decoration.stroke_width_px, bounds.width / 2.0, bounds.height / 2.0});
    if (radius == 0.0 && stroke == 0.0 && left == std::floor(left) && top == std::floor(top)
        && right == std::floor(right) && bottom == std::floor(bottom)) {
        return draw_solid_rectangle(destination,
                                    PixelRect{.x      = x0,
                                              .y      = y0,
                                              .width  = static_cast<std::uint32_t>(width),
                                              .height = static_cast<std::uint32_t>(height)},
                                    to_srgb_color(item.color));
    }
    PixelBuffer pixels(width, height, PixelFormat::Rgba16);
    const auto  stroke_color = decoration.stroke_color.value_or(NativeArgbColor{});
    const auto  fill_alpha   = item.color.alpha / 255.0;
    const auto  stroke_alpha = stroke_color.alpha / 255.0;
    const auto  linear       = [](std::uint8_t value) {
        const auto encoded = value / 255.0;
        return encoded <= 0.04045 ? encoded / 12.92 : std::pow((encoded + 0.055) / 1.055, 2.4);
    };
    const auto encode = [](double value) {
        const auto encoded =
            value <= 0.0031308 ? value * 12.92 : 1.055 * std::pow(value, 1.0 / 2.4) - 0.055;
        return static_cast<std::uint16_t>(std::round(std::clamp(encoded, 0.0, 1.0) * 65535.0));
    };
    const std::array<double, 3> fill_rgb{
        linear(item.color.red), linear(item.color.green), linear(item.color.blue)};
    const std::array<double, 3> stroke_rgb{
        linear(stroke_color.red), linear(stroke_color.green), linear(stroke_color.blue)};
    const std::array<std::uint16_t, 4> fill_rgba{
        static_cast<std::uint16_t>(item.color.red * 257u),
        static_cast<std::uint16_t>(item.color.green * 257u),
        static_cast<std::uint16_t>(item.color.blue * 257u),
        static_cast<std::uint16_t>(item.color.alpha * 257u),
    };
    for (std::size_t y = 0; y < height; ++y) {
        auto row = pixels.row(y);
        for (std::size_t x = 0; x < width; ++x) {
            const auto px = static_cast<double>(x0) + static_cast<double>(x);
            const auto py = static_cast<double>(y0) + static_cast<double>(y);
            const auto l  = std::max(px, left) - bounds.x;
            const auto t  = std::max(py, top) - bounds.y;
            const auto r  = std::min(px + 1.0, right) - bounds.x;
            const auto b  = std::min(py + 1.0, bottom) - bounds.y;
            const auto outer =
                rounded_rectangle_area(l, t, r, b, bounds.width, bounds.height, radius);
            const auto inner = stroke == 0.0
                                   ? outer
                                   : rounded_rectangle_area(l - stroke,
                                                            t - stroke,
                                                            r - stroke,
                                                            b - stroke,
                                                            bounds.width - 2.0 * stroke,
                                                            bounds.height - 2.0 * stroke,
                                                            std::max(0.0, radius - stroke));
            const auto ring  = std::clamp(outer - inner, 0.0, outer);
            const auto alpha = fill_alpha * outer + stroke_alpha * (1.0 - fill_alpha) * ring;
            std::array<std::uint16_t, 4> rgba{};
            if (outer == 1.0 && ring == 0.0) {
                rgba = fill_rgba;
            } else if (alpha > 0.0) {
                for (std::size_t channel = 0; channel < 3; ++channel) {
                    rgba[channel] =
                        encode((fill_rgb[channel] * fill_alpha * (outer - stroke_alpha * ring)
                                + stroke_rgb[channel] * stroke_alpha * ring)
                               / alpha);
                }
                rgba[3] =
                    static_cast<std::uint16_t>(std::round(std::clamp(alpha, 0.0, 1.0) * 65535.0));
            }
            std::memcpy(row.data() + x * sizeof(rgba), rgba.data(), sizeof(rgba));
        }
    }
    return ColorManagedCompositor::composite(
        destination, DecodedImage(std::move(pixels), ImageFormat::Png), x0, y0);
}

[[nodiscard]] ImageResult<void> render_divider(DecodedImage                   &destination,
                                               const NativeDividerInfoBarItem &divider)
{
    if (divider.decoration.has_value()) {
        return render_rectangle_decoration(destination, divider);
    }
    const auto clipped = clip_primitive_bounds(
        divider.bounds,
        divider.clip_bounds,
        PixelSize{
            .width  = static_cast<std::uint32_t>(destination.pixels().width()),
            .height = static_cast<std::uint32_t>(destination.pixels().height()),
        });
    if (!clipped.succeeded()) {
        return ImageResult<void>::failure(clipped.error());
    }

    if (!clipped.value().has_value()) {
        return ImageResult<void>::success();
    }

    return draw_solid_rectangle(destination, *clipped.value(), to_srgb_color(divider.color));
}

[[nodiscard]] ImageResult<void> render_info_bar_items(DecodedImage                 &destination,
                                                      const NativeInfoBarPlan      &info_bar,
                                                      InfoBarTextRenderer          *text_renderer,
                                                      InfoBarTextRenderDiagnostics &diagnostics,
                                                      RasterFrameRenderTiming      *timing)
{
    for (const auto &item : info_bar.items) {
        if (const auto *logo = std::get_if<NativeLogoInfoBarItem>(&item); logo != nullptr) {
            InfoBarLogoRenderTiming logo_timing;
            const auto              result = InfoBarLogoRenderer::render(
                destination, *logo, timing == nullptr ? nullptr : &logo_timing);
            if (timing != nullptr) {
                add_logo_timing(*timing, logo_timing);
            }
            if (!result.succeeded()) {
                return result;
            }
            continue;
        }

        if (const auto *text = std::get_if<NativeTextInfoBarItem>(&item); text != nullptr) {
            if (text_renderer == nullptr) {
                return make_void_failure(
                    ImageErrorCode::InvalidInput,
                    "Text rasterization requires an initialized text renderer.");
            }

            InfoBarTextRenderTiming text_timing;
            const auto              result = text_renderer->render(
                destination, *text, diagnostics, timing == nullptr ? nullptr : &text_timing);
            if (timing != nullptr) {
                add_text_timing(*timing, text_timing);
            }
            if (!result.succeeded()) {
                return result;
            }
            continue;
        }

        if (const auto *divider = std::get_if<NativeDividerInfoBarItem>(&item);
            divider != nullptr) {
            const auto connector_started = SteadyClock::now();
            const auto result            = render_divider(destination, *divider);
            if (timing != nullptr) {
                timing->connector_render_microseconds += elapsed_microseconds(connector_started);
            }
            if (!result.succeeded()) {
                return result;
            }
            continue;
        }

        const auto *connector = std::get_if<NativeConnectorInfoBarItem>(&item);
        if (connector == nullptr) {
            continue;
        }

        if (connector->render_kind == NativeConnectorRenderKind::PrimitiveVerticalLine) {
            const auto connector_started = SteadyClock::now();
            const auto result            = render_primitive_connector(destination, *connector);
            if (timing != nullptr) {
                timing->connector_render_microseconds += elapsed_microseconds(connector_started);
            }
            if (!result.succeeded()) {
                return result;
            }
            continue;
        }

        if (connector->render_kind != NativeConnectorRenderKind::Glyph || text_renderer == nullptr
            || !connector->symbol.has_value() || !connector->font_path.has_value()
            || !connector->font_size_px.has_value()) {
            return make_void_failure(ImageErrorCode::InvalidInput,
                                     "Glyph Connector lacks final text-rasterization data.");
        }

        const NativeTextInfoBarItem glyph{
            .id              = connector->id,
            .bounds          = connector->bounds,
            .clip_bounds     = connector->clip_bounds,
            .text            = *connector->symbol,
            .font_path       = *connector->font_path,
            .color           = connector->color,
            .font_size_px    = *connector->font_size_px,
            .font_face_index = connector->font_face_index,
        };
        InfoBarTextRenderTiming text_timing;
        const auto              result = text_renderer->render(
            destination, glyph, diagnostics, timing == nullptr ? nullptr : &text_timing);
        if (timing != nullptr) {
            add_text_timing(*timing, text_timing);
        }
        if (!result.succeeded()) {
            return result;
        }
    }

    return ImageResult<void>::success();
}

// ============================================================================
// Viewport ROI rasterization (Contract v11): allocate only output_size pixels.
// ============================================================================

[[nodiscard]] DecodedImage clone_decoded_image(const DecodedImage &source)
{
    const auto &pixels = source.pixels();
    PixelBuffer copy(pixels.width(), pixels.height(), pixels.format());
    for (std::size_t y = 0; y < pixels.height(); ++y) {
        std::memcpy(copy.row(y).data(), pixels.row(y).data(), pixels.tight_row_stride());
    }
    return DecodedImage(std::move(copy), source.source_format(), source.color_profile());
}

[[nodiscard]] double viewport_blur_sigma(double intensity,
                                           double virtual_width,
                                           double virtual_height) noexcept
{
    const auto short_edge = std::min(virtual_width, virtual_height);
    return std::max(0.5,
                    short_edge * kMaxBackgroundBlurRatio * std::clamp(intensity, 0.0, 1.0)
                        / std::sqrt(3.0));
}

[[nodiscard]] BackgroundCoverAxisSamples
viewport_cover_axis_samples(double      virtual_coordinate,
                            std::size_t min_idx,
                            std::size_t max_idx,
                            double      scale,
                            double      source_crop) noexcept
{
    const auto coordinate = std::clamp(((virtual_coordinate + 0.5) / scale) + source_crop - 0.5,
                                       static_cast<double>(min_idx),
                                       static_cast<double>(max_idx));
    const auto first      = static_cast<std::size_t>(std::floor(coordinate));
    return BackgroundCoverAxisSamples{
        .first  = first,
        .last   = std::min(first + 1, max_idx),
        .weight = coordinate - static_cast<double>(first),
    };
}

[[nodiscard]] std::optional<PixelRect>
viewport_opaque_photo_interior(const DecodedImage           &source,
                                 const NativeCompositionPlan  &composition,
                                 const NativeRenderViewport   &viewport) noexcept
{
    if (source.pixels().format_info().has_alpha) {
        return std::nullopt;
    }

    const auto radius = composition.photo.has_value() ? composition.photo->corner_radius_px : 0.0;
    const auto p_left = viewport.photo_bounds_px.x - viewport.origin_x_px;
    const auto p_top  = viewport.photo_bounds_px.y - viewport.origin_y_px;
    const auto p_right  = p_left + viewport.photo_bounds_px.width;
    const auto p_bottom = p_top + viewport.photo_bounds_px.height;
    const auto margin   = radius > 0.0 ? std::ceil(radius) + 1.0 : 1.0;

    const auto out_w = static_cast<std::int64_t>(viewport.output_size.width);
    const auto out_h = static_cast<std::int64_t>(viewport.output_size.height);
    const auto ix0   = std::max<std::int64_t>(0, static_cast<std::int64_t>(std::ceil(p_left + margin)));
    const auto iy0   = std::max<std::int64_t>(0, static_cast<std::int64_t>(std::ceil(p_top + margin)));
    const auto ix1   = std::min<std::int64_t>(out_w, static_cast<std::int64_t>(std::floor(p_right - margin)));
    const auto iy1   = std::min<std::int64_t>(out_h, static_cast<std::int64_t>(std::floor(p_bottom - margin)));
    if (ix1 <= ix0 || iy1 <= iy0) {
        return std::nullopt;
    }

    return PixelRect{
        .x      = ix0,
        .y      = iy0,
        .width  = static_cast<std::uint32_t>(ix1 - ix0),
        .height = static_cast<std::uint32_t>(iy1 - iy0),
    };
}

[[nodiscard]] ImageResult<void>
render_viewport_image_background(DecodedImage                                  &destination,
                                 const DecodedImage                            &source,
                                 const NativeRenderViewport                    &viewport,
                                 const CropWindow                              &crop_window,
                                 const std::optional<NativeNormalizedCropRect> &normalized_crop,
                                 double                                         blur_intensity,
                                 const PixelRect                               *opaque_photo_region,
                                 RasterFrameRenderTiming                       *timing,
                                 BlurredBackgroundWorkCache                    *blur_cache)
{
    const auto &source_pixels      = source.pixels();
    auto       &destination_pixels = destination.pixels();
    if (source_pixels.format() != destination_pixels.format()) {
        return make_void_failure(
            ImageErrorCode::InvalidInput,
            "Image Background sampling requires matching source and destination pixel formats.");
    }

    const auto cover_started = timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
    const auto fallback      = make_opaque_background_fallback(source_pixels.format_info());
    const auto transform     = make_background_cover_transform(
        crop_window, viewport.virtual_canvas_width_px, viewport.virtual_canvas_height_px);
    const auto out_w = destination_pixels.width();
    const auto out_h = destination_pixels.height();

    const auto inside_opaque = [opaque_photo_region](std::size_t x, std::size_t y) noexcept {
        return opaque_photo_region != nullptr
               && static_cast<std::int64_t>(x) >= opaque_photo_region->x
               && static_cast<std::int64_t>(x)
                      < opaque_photo_region->x
                            + static_cast<std::int64_t>(opaque_photo_region->width)
               && static_cast<std::int64_t>(y) >= opaque_photo_region->y
               && static_cast<std::int64_t>(y)
                      < opaque_photo_region->y
                            + static_cast<std::int64_t>(opaque_photo_region->height);
    };

    if (blur_intensity <= std::numeric_limits<double>::epsilon()) {
        for (std::size_t vy = 0; vy < out_h; ++vy) {
            const auto ys = viewport_cover_axis_samples(viewport.origin_y_px + static_cast<double>(vy),
                                                        crop_window.min_y,
                                                        crop_window.max_y,
                                                        transform.scale,
                                                        transform.source_crop_y);
            for (std::size_t vx = 0; vx < out_w; ++vx) {
                if (inside_opaque(vx, vy)) {
                    continue;
                }
                const auto xs =
                    viewport_cover_axis_samples(viewport.origin_x_px + static_cast<double>(vx),
                                                crop_window.min_x,
                                                crop_window.max_x,
                                                transform.scale,
                                                transform.source_crop_x);
                write_background_pixel(destination_pixels,
                                       vx,
                                       vy,
                                       read_cover_background_pixel(source_pixels, fallback, xs, ys));
            }
        }
        if (timing != nullptr) {
            timing->background_cover_microseconds = elapsed_microseconds(cover_started);
        }
        return ImageResult<void>::success();
    }

    const auto virtual_w     = viewport.virtual_canvas_width_px;
    const auto virtual_h     = viewport.virtual_canvas_height_px;
    const auto sigma         = viewport_blur_sigma(blur_intensity, virtual_w, virtual_h);
    constexpr double working_long_edge = 512.0;
    const auto work_scale = std::min(1.0, working_long_edge / std::max(virtual_w, virtual_h));
    auto       work_width = std::max<std::size_t>(1, static_cast<std::size_t>(std::round(virtual_w * work_scale)));
    auto       work_height =
        std::max<std::size_t>(1, static_cast<std::size_t>(std::round(virtual_h * work_scale)));
    const bool reduced =
        work_scale < 1.0
        && sigma * std::min(static_cast<double>(work_width) / virtual_w,
                            static_cast<double>(work_height) / virtual_h)
               >= 2.0;

    if (reduced) {
        const auto canonicalize_bits = [](double value) noexcept {
            return std::bit_cast<std::uint64_t>(value == 0.0 ? 0.0 : value);
        };
        const auto effective_crop = normalized_crop.value_or(NativeNormalizedCropRect{});
        const BlurredBackgroundWorkKey cache_key{
            .virtual_width_bits  = canonicalize_bits(virtual_w),
            .virtual_height_bits = canonicalize_bits(virtual_h),
            .blur_intensity_bits = canonicalize_bits(blur_intensity),
            .crop_x_bits         = canonicalize_bits(effective_crop.x),
            .crop_y_bits         = canonicalize_bits(effective_crop.y),
            .crop_width_bits     = canonicalize_bits(effective_crop.width),
            .crop_height_bits    = canonicalize_bits(effective_crop.height),
            .format              = source_pixels.format(),
        };
        const DecodedImage *cached_work =
            blur_cache != nullptr ? blur_cache->find(cache_key) : nullptr;
        std::optional<DecodedImage> owned_work;
        if (cached_work == nullptr) {
            PixelBuffer work_pixels(work_width, work_height, source_pixels.format());
            const auto  work_transform = make_background_cover_transform(
                crop_window, static_cast<double>(work_width), static_cast<double>(work_height));
            for (std::size_t y = 0; y < work_height; ++y) {
                const auto ys = background_cover_axis_samples(y,
                                                              crop_window.min_y,
                                                              crop_window.max_y,
                                                              work_transform.scale,
                                                              work_transform.source_crop_y);
                for (std::size_t x = 0; x < work_width; ++x) {
                    const auto xs = background_cover_axis_samples(x,
                                                                  crop_window.min_x,
                                                                  crop_window.max_x,
                                                                  work_transform.scale,
                                                                  work_transform.source_crop_x);
                    write_background_pixel(
                        work_pixels, x, y, read_cover_background_pixel(source_pixels, fallback, xs, ys));
                }
            }
            if (timing != nullptr) {
                timing->background_cover_microseconds = elapsed_microseconds(cover_started);
            }

            const auto blur_started = timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
            const auto sigma_x      = sigma * static_cast<double>(work_width) / virtual_w;
            const auto sigma_y      = sigma * static_cast<double>(work_height) / virtual_h;
            const auto radius_x     = static_cast<std::size_t>(std::ceil(3.0 * sigma_x));
            const auto radius_y     = static_cast<std::size_t>(std::ceil(3.0 * sigma_y));
            const auto buf_size     = std::max(work_width + 2 * radius_x, work_height + 2 * radius_y);
            std::vector<BackgroundPixel> work_buffer(buf_size);
            gaussian_background_pass(work_pixels, background_gaussian_kernel(sigma_x), true, work_buffer);
            gaussian_background_pass(work_pixels, background_gaussian_kernel(sigma_y), false, work_buffer);
            if (timing != nullptr) {
                timing->background_blur_microseconds = elapsed_microseconds(blur_started);
            }
            owned_work.emplace(std::move(work_pixels), source.source_format(), source.color_profile());
            if (blur_cache != nullptr) {
                blur_cache->insert(cache_key, *owned_work);
            }
            cached_work = &*owned_work;
        } else if (timing != nullptr) {
            timing->background_cover_microseconds = 0;
        }

        const auto  upsample_started = timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
        const auto &work_pixels      = cached_work->pixels();
        const auto  maximum          = work_pixels.format_info().bits_per_channel == 16 ? 65535.0 : 255.0;
        for (std::size_t vy = 0; vy < out_h; ++vy) {
            const auto sy_coord = std::clamp(
                ((viewport.origin_y_px + static_cast<double>(vy) + 0.5) * static_cast<double>(work_height)
                 / virtual_h)
                    - 0.5,
                0.0,
                static_cast<double>(work_height - 1));
            const auto y0 = static_cast<std::size_t>(std::floor(sy_coord));
            const auto y1 = std::min(y0 + 1, work_height - 1);
            const auto wy = sy_coord - static_cast<double>(y0);
            for (std::size_t vx = 0; vx < out_w; ++vx) {
                if (inside_opaque(vx, vy)) {
                    continue;
                }
                const auto sx_coord = std::clamp(
                    ((viewport.origin_x_px + static_cast<double>(vx) + 0.5)
                     * static_cast<double>(work_width) / virtual_w)
                        - 0.5,
                    0.0,
                    static_cast<double>(work_width - 1));
                const auto x0 = static_cast<std::size_t>(std::floor(sx_coord));
                const auto x1 = std::min(x0 + 1, work_width - 1);
                const auto wx = sx_coord - static_cast<double>(x0);
                const auto tl = read_background_pixel(work_pixels, x0, y0);
                const auto tr = read_background_pixel(work_pixels, x1, y0);
                const auto bl = read_background_pixel(work_pixels, x0, y1);
                const auto br = read_background_pixel(work_pixels, x1, y1);
                const auto interp = [wx, wy](double a, double b, double c, double d) {
                    const auto top    = a + (b - a) * wx;
                    const auto bottom = c + (d - c) * wx;
                    return top + (bottom - top) * wy;
                };
                write_background_pixel(
                    destination_pixels,
                    vx,
                    vy,
                    BackgroundPixel{
                        .red   = quantize_background_sample(interp(tl.red, tr.red, bl.red, br.red), maximum),
                        .green = quantize_background_sample(interp(tl.green, tr.green, bl.green, br.green),
                                                            maximum),
                        .blue  = quantize_background_sample(interp(tl.blue, tr.blue, bl.blue, br.blue), maximum),
                        .alpha = static_cast<std::uint16_t>(maximum),
                    });
            }
        }
        if (timing != nullptr) {
            timing->background_upsample_microseconds = elapsed_microseconds(upsample_started);
        }
        return ImageResult<void>::success();
    }

    // Low blur intensity or small virtual canvas: evaluate cover + Gaussian on a bounded local halo window.
    const auto radius_x = static_cast<std::size_t>(std::ceil(3.0 * sigma));
    const auto radius_y = radius_x;
    const auto bpp      = source_pixels.format_info().bytes_per_pixel;
    const auto win_w    = out_w + 2U * radius_x;
    const auto win_h    = out_h + 2U * radius_y;
    const auto win_bytes =
        static_cast<std::uint64_t>(win_w) * static_cast<std::uint64_t>(win_h) * bpp;
    const auto line_bytes =
        static_cast<std::uint64_t>(std::max(win_w, win_h) + 2U * radius_x) * sizeof(BackgroundPixel);
    if (win_bytes + line_bytes > kBackgroundWorkBufferBudgetBytes) {
        // Fallback to direct virtual cover sampling if local halo exceeds work budget.
        for (std::size_t vy = 0; vy < out_h; ++vy) {
            const auto ys = viewport_cover_axis_samples(viewport.origin_y_px + static_cast<double>(vy),
                                                        crop_window.min_y,
                                                        crop_window.max_y,
                                                        transform.scale,
                                                        transform.source_crop_y);
            for (std::size_t vx = 0; vx < out_w; ++vx) {
                if (inside_opaque(vx, vy)) {
                    continue;
                }
                const auto xs =
                    viewport_cover_axis_samples(viewport.origin_x_px + static_cast<double>(vx),
                                                crop_window.min_x,
                                                crop_window.max_x,
                                                transform.scale,
                                                transform.source_crop_x);
                write_background_pixel(destination_pixels,
                                       vx,
                                       vy,
                                       read_cover_background_pixel(source_pixels, fallback, xs, ys));
            }
        }
        if (timing != nullptr) {
            timing->background_cover_microseconds = elapsed_microseconds(cover_started);
        }
        return ImageResult<void>::success();
    }

    PixelBuffer window(win_w, win_h, source_pixels.format());
    const auto  v_len_x = std::max<std::size_t>(1, static_cast<std::size_t>(std::ceil(virtual_w)));
    const auto  v_len_y = std::max<std::size_t>(1, static_cast<std::size_t>(std::ceil(virtual_h)));
    for (std::size_t wy = 0; wy < win_h; ++wy) {
        const auto virt_y =
            static_cast<std::int64_t>(std::floor(viewport.origin_y_px)) + static_cast<std::int64_t>(wy)
            - static_cast<std::int64_t>(radius_y);
        const auto ry = reflected_background_index(virt_y, v_len_y);
        const auto ys = viewport_cover_axis_samples(static_cast<double>(ry),
                                                    crop_window.min_y,
                                                    crop_window.max_y,
                                                    transform.scale,
                                                    transform.source_crop_y);
        for (std::size_t wx = 0; wx < win_w; ++wx) {
            const auto virt_x = static_cast<std::int64_t>(std::floor(viewport.origin_x_px))
                                + static_cast<std::int64_t>(wx)
                                - static_cast<std::int64_t>(radius_x);
            const auto rx = reflected_background_index(virt_x, v_len_x);
            const auto xs = viewport_cover_axis_samples(static_cast<double>(rx),
                                                        crop_window.min_x,
                                                        crop_window.max_x,
                                                        transform.scale,
                                                        transform.source_crop_x);
            write_background_pixel(window, wx, wy, read_cover_background_pixel(source_pixels, fallback, xs, ys));
        }
    }
    if (timing != nullptr) {
        timing->background_cover_microseconds = elapsed_microseconds(cover_started);
    }

    const auto blur_started = timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
    const auto kernel       = background_gaussian_kernel(sigma);
    std::vector<BackgroundPixel> work_buffer(std::max(win_w, win_h) + 2U * radius_x);
    gaussian_background_pass(window, kernel, true, work_buffer);
    gaussian_background_pass(window, kernel, false, work_buffer);
    for (std::size_t vy = 0; vy < out_h; ++vy) {
        for (std::size_t vx = 0; vx < out_w; ++vx) {
            if (inside_opaque(vx, vy)) {
                continue;
            }
            write_background_pixel(
                destination_pixels, vx, vy, read_background_pixel(window, vx + radius_x, vy + radius_y));
        }
    }
    if (timing != nullptr) {
        timing->background_blur_microseconds = elapsed_microseconds(blur_started);
    }
    return ImageResult<void>::success();
}

struct ViewportAxisSamples {
    std::size_t first    = 0;
    std::size_t last     = 0;
    double      begin    = 0.0;
    double      end      = 0.0;
    bool        area     = false;
    double      coverage = 0.0;

    [[nodiscard]] double weight(std::size_t index) const noexcept
    {
        if (area) {
            return std::max(0.0,
                            std::min(end, static_cast<double>(index + 1))
                                - std::max(begin, static_cast<double>(index)))
                   / (end - begin);
        }
        if (first == last) {
            return 1.0;
        }
        const auto fraction = begin - static_cast<double>(first);
        return index == first ? 1.0 - fraction : fraction;
    }
};

[[nodiscard]] ViewportAxisSamples viewport_photo_axis_samples(double      p0,
                                                                double      p1,
                                                                double      crop_begin,
                                                                double      crop_end,
                                                                std::size_t min_idx,
                                                                std::size_t max_idx,
                                                                double      target_size) noexcept
{
    const auto overlap_start = std::max(p0, 0.0);
    const auto overlap_end   = std::min(p1, target_size);
    const auto coverage      = std::clamp(overlap_end - overlap_start, 0.0, 1.0);
    if (coverage <= 0.0) {
        return ViewportAxisSamples{.coverage = 0.0};
    }

    const auto crop_length = crop_end - crop_begin;
    const auto scale       = crop_length / target_size;
    if (crop_length > target_size) {
        const auto begin = crop_begin + overlap_start * scale;
        const auto end   = std::min(crop_begin + overlap_end * scale, crop_end);
        if (end <= begin) {
            return ViewportAxisSamples{.coverage = 0.0};
        }
        const auto first = static_cast<std::size_t>(std::clamp<std::int64_t>(
            static_cast<std::int64_t>(std::floor(begin)),
            static_cast<std::int64_t>(min_idx),
            static_cast<std::int64_t>(max_idx)));
        const auto last  = static_cast<std::size_t>(std::clamp<std::int64_t>(
            static_cast<std::int64_t>(std::ceil(end)) - 1,
            static_cast<std::int64_t>(first),
            static_cast<std::int64_t>(max_idx)));
        return ViewportAxisSamples{
            .first    = first,
            .last     = last,
            .begin    = begin,
            .end      = end,
            .area     = true,
            .coverage = coverage,
        };
    }

    const auto coordinate = std::clamp(crop_begin + (p0 + 0.5) * scale - 0.5,
                                       static_cast<double>(min_idx),
                                       static_cast<double>(max_idx));
    const auto first      = static_cast<std::size_t>(std::floor(coordinate));
    return ViewportAxisSamples{
        .first    = first,
        .last     = std::min(first + 1, max_idx),
        .begin    = coordinate,
        .end      = coordinate,
        .area     = false,
        .coverage = coverage,
    };
}

[[nodiscard]] ImageResult<void>
render_viewport_photo(DecodedImage                &destination,
                      const DecodedImage          &source,
                      const NativeCompositionPlan &composition,
                      const NativeRenderViewport  &viewport,
                      const CropWindow            &crop_window,
                      RasterFrameRenderTiming     *timing)
{
    const auto &src_pixels = source.pixels();
    const auto  src_info   = src_pixels.format_info();
    const auto  p_left     = viewport.photo_bounds_px.x - viewport.origin_x_px;
    const auto  p_top      = viewport.photo_bounds_px.y - viewport.origin_y_px;
    const auto  photo_w    = viewport.photo_bounds_px.width;
    const auto  photo_h    = viewport.photo_bounds_px.height;
    const auto  p_right    = p_left + photo_w;
    const auto  p_bottom   = p_top + photo_h;
    const auto  out_w      = static_cast<std::int64_t>(viewport.output_size.width);
    const auto  out_h      = static_cast<std::int64_t>(viewport.output_size.height);

    const auto vx0 = std::clamp<std::int64_t>(static_cast<std::int64_t>(std::floor(p_left)), 0, out_w);
    const auto vy0 = std::clamp<std::int64_t>(static_cast<std::int64_t>(std::floor(p_top)), 0, out_h);
    const auto vx1 = std::clamp<std::int64_t>(static_cast<std::int64_t>(std::ceil(p_right)), 0, out_w);
    const auto vy1 = std::clamp<std::int64_t>(static_cast<std::int64_t>(std::ceil(p_bottom)), 0, out_h);
    if (vx0 >= vx1 || vy0 >= vy1) {
        return ImageResult<void>::success();
    }

    const auto corner_radius = composition.photo.has_value() ? composition.photo->corner_radius_px : 0.0;
    const auto roi_w         = static_cast<std::size_t>(vx1 - vx0);
    const auto roi_h         = static_cast<std::size_t>(vy1 - vy0);
    const auto maximum       = src_info.bits_per_channel == 16 ? 65535.0 : 255.0;
    const auto quantize      = [maximum](double value) {
        return static_cast<std::uint16_t>(std::clamp(std::round(value), 0.0, maximum));
    };

    const bool exact_opaque_rect = !src_info.has_alpha && corner_radius <= 0.0
                                   && p_left == std::floor(p_left) && p_top == std::floor(p_top)
                                   && photo_w == std::floor(photo_w) && photo_h == std::floor(photo_h);
    if (exact_opaque_rect) {
        auto &dst_pixels = destination.pixels();
        for (std::size_t ry = 0; ry < roi_h; ++ry) {
            const auto vy = static_cast<double>(vy0 + static_cast<std::int64_t>(ry));
            const auto ys = viewport_photo_axis_samples(vy - p_top,
                                                        vy + 1.0 - p_top,
                                                        crop_window.begin_y,
                                                        crop_window.end_y,
                                                        crop_window.min_y,
                                                        crop_window.max_y,
                                                        photo_h);
            if (ys.coverage <= 0.0) {
                continue;
            }
            for (std::size_t rx = 0; rx < roi_w; ++rx) {
                const auto vx = static_cast<double>(vx0 + static_cast<std::int64_t>(rx));
                const auto xs = viewport_photo_axis_samples(vx - p_left,
                                                            vx + 1.0 - p_left,
                                                            crop_window.begin_x,
                                                            crop_window.end_x,
                                                            crop_window.min_x,
                                                            crop_window.max_x,
                                                            photo_w);
                if (xs.coverage <= 0.0) {
                    continue;
                }
                std::array<double, 3> rgb{};
                for (auto sy = ys.first; sy <= ys.last; ++sy) {
                    const auto wy = ys.weight(sy);
                    for (auto sx = xs.first; sx <= xs.last; ++sx) {
                        const auto sample = read_background_pixel(src_pixels, sx, sy);
                        const auto w      = wy * xs.weight(sx);
                        rgb[0] += sample.red * w;
                        rgb[1] += sample.green * w;
                        rgb[2] += sample.blue * w;
                    }
                }
                write_background_pixel(dst_pixels,
                                       static_cast<std::size_t>(vx0) + rx,
                                       static_cast<std::size_t>(vy0) + ry,
                                       BackgroundPixel{
                                           .red   = quantize(rgb[0]),
                                           .green = quantize(rgb[1]),
                                           .blue  = quantize(rgb[2]),
                                           .alpha = static_cast<std::uint16_t>(maximum),
                                       });
            }
        }
        return ImageResult<void>::success();
    }

    const auto  roi_format = src_info.bits_per_channel == 16 ? PixelFormat::Rgba16 : PixelFormat::Rgba8;
    PixelBuffer roi_pixels(roi_w, roi_h, roi_format);
    for (std::size_t ry = 0; ry < roi_h; ++ry) {
        const auto vy = static_cast<double>(vy0 + static_cast<std::int64_t>(ry));
        const auto ys = viewport_photo_axis_samples(vy - p_top,
                                                    vy + 1.0 - p_top,
                                                    crop_window.begin_y,
                                                    crop_window.end_y,
                                                    crop_window.min_y,
                                                    crop_window.max_y,
                                                    photo_h);
        for (std::size_t rx = 0; rx < roi_w; ++rx) {
            const auto vx = static_cast<double>(vx0 + static_cast<std::int64_t>(rx));
            const auto xs = viewport_photo_axis_samples(vx - p_left,
                                                        vx + 1.0 - p_left,
                                                        crop_window.begin_x,
                                                        crop_window.end_x,
                                                        crop_window.min_x,
                                                        crop_window.max_x,
                                                        photo_w);
            const auto edge_coverage = xs.coverage * ys.coverage;
            if (edge_coverage <= 0.0) {
                write_background_pixel(roi_pixels, rx, ry, BackgroundPixel{});
                continue;
            }
            double                alpha = 0.0;
            std::array<double, 3> premultiplied{};
            for (auto sy = ys.first; sy <= ys.last; ++sy) {
                const auto wy = ys.weight(sy);
                for (auto sx = xs.first; sx <= xs.last; ++sx) {
                    const auto sample         = read_background_pixel(src_pixels, sx, sy);
                    const auto w              = wy * xs.weight(sx);
                    const auto weighted_alpha = static_cast<double>(sample.alpha) * w;
                    alpha += weighted_alpha;
                    premultiplied[0] += sample.red * weighted_alpha / maximum;
                    premultiplied[1] += sample.green * weighted_alpha / maximum;
                    premultiplied[2] += sample.blue * weighted_alpha / maximum;
                }
            }
            auto corner_coverage = 1.0;
            if (corner_radius > 0.0) {
                corner_coverage = std::clamp(
                    0.5
                        - rounded_photo_distance(vx + 0.5 - p_left,
                                                 vy + 0.5 - p_top,
                                                 photo_w,
                                                 photo_h,
                                                 corner_radius),
                    0.0,
                    1.0);
            }
            const auto unpremultiply = alpha > 0.0 ? maximum / alpha : 0.0;
            write_background_pixel(roi_pixels,
                                   rx,
                                   ry,
                                   BackgroundPixel{
                                       .red   = quantize(premultiplied[0] * unpremultiply),
                                       .green = quantize(premultiplied[1] * unpremultiply),
                                       .blue  = quantize(premultiplied[2] * unpremultiply),
                                       .alpha = quantize(alpha * edge_coverage * corner_coverage),
                                   });
        }
    }

    DecodedImage roi_image(std::move(roi_pixels), source.source_format(), source.color_profile());
    return ColorManagedCompositor::composite(
        destination,
        roi_image,
        vx0,
        vy0,
        ColorRenderingIntent::RelativeColorimetric,
        timing != nullptr ? &timing->photo_composite : nullptr);
}

[[nodiscard]] ImageResult<void>
render_viewport_shadow(DecodedImage               &destination,
                       const NativeRenderViewport &viewport,
                       double                      intensity,
                       double                      corner_radius)
{
    if (intensity <= std::numeric_limits<double>::epsilon()) {
        return ImageResult<void>::success();
    }

    auto      &pixels        = destination.pixels();
    const auto radius        = std::max(0.5, (6.0 + intensity * 32.0) * viewport.shadow_radius_scale);
    const auto maximum       = pixels.format_info().bits_per_channel == 16 ? 65535U : 255U;
    const auto has_alpha     = pixels.format_info().has_alpha;
    const auto p_left        = viewport.photo_bounds_px.x - viewport.origin_x_px;
    const auto p_top         = viewport.photo_bounds_px.y - viewport.origin_y_px;
    const auto photo_w       = viewport.photo_bounds_px.width;
    const auto photo_h       = viewport.photo_bounds_px.height;
    const auto out_w         = static_cast<std::int64_t>(pixels.width());
    const auto out_h         = static_cast<std::int64_t>(pixels.height());
    const auto x_start       = std::clamp<std::int64_t>(static_cast<std::int64_t>(std::floor(p_left - radius)), 0, out_w);
    const auto x_end         = std::clamp<std::int64_t>(static_cast<std::int64_t>(std::ceil(p_left + photo_w + radius)), 0, out_w);
    const auto y_start       = std::clamp<std::int64_t>(static_cast<std::int64_t>(std::floor(p_top - radius)), 0, out_h);
    const auto y_end         = std::clamp<std::int64_t>(static_cast<std::int64_t>(std::ceil(p_top + photo_h + radius)), 0, out_h);

    for (auto vy = y_start; vy < y_end; ++vy) {
        const auto cy = static_cast<double>(vy) + 0.5 - p_top;
        for (auto vx = x_start; vx < x_end; ++vx) {
            const auto cx = static_cast<double>(vx) + 0.5 - p_left;
            double     distance = 0.0;
            if (corner_radius > 0.0) {
                const auto d = rounded_photo_distance(cx, cy, photo_w, photo_h, corner_radius);
                if (d <= 0.5) {
                    continue;
                }
                distance = d + 0.5;
            } else {
                if (cx >= 0.0 && cx < photo_w && cy >= 0.0 && cy < photo_h) {
                    continue;
                }
                const auto edge_right  = std::max(0.5, photo_w - 0.5);
                const auto edge_bottom = std::max(0.5, photo_h - 0.5);
                const auto dx = cx < 0.5 ? 0.5 - cx : (cx > edge_right ? cx - edge_right : 0.0);
                const auto dy = cy < 0.5 ? 0.5 - cy : (cy > edge_bottom ? cy - edge_bottom : 0.0);
                distance      = std::sqrt(dx * dx + dy * dy);
            }
            if (distance >= radius) {
                continue;
            }
            const auto opacity = std::clamp(intensity * 0.55 * (1.0 - distance / radius), 0.0, 1.0);
            auto       pixel = read_background_pixel(pixels, static_cast<std::size_t>(vx), static_cast<std::size_t>(vy));
            apply_shadow_to_background_pixel(pixel, opacity, maximum, has_alpha);
            write_background_pixel(pixels, static_cast<std::size_t>(vx), static_cast<std::size_t>(vy), pixel);
        }
    }

    return ImageResult<void>::success();
}

} // namespace

const DecodedImage *BlurredBackgroundWorkCache::find(const BlurredBackgroundWorkKey &key) noexcept
{
    if (_entry_limit == 0) {
        return nullptr;
    }
    for (auto it = _entries.begin(); it != _entries.end(); ++it) {
        if (it->key == key) {
            _entries.splice(_entries.begin(), _entries, it);
            return &it->blurred_work;
        }
    }
    return nullptr;
}

void BlurredBackgroundWorkCache::insert(const BlurredBackgroundWorkKey &key,
                                        const DecodedImage             &blurred_work) noexcept
{
    if (_entry_limit == 0) {
        return;
    }
    try {
        while (_entries.size() >= _entry_limit) {
            _entries.pop_back();
        }
        _entries.push_front(Entry{
            .key          = key,
            .blurred_work = clone_decoded_image(blurred_work),
        });
    } catch (...) {
    }
}

ImageResult<DecodedImage>
RasterFrameRenderer::render(const DecodedImage           &source,
                            const NativeCompositionPlan  &composition,
                            InfoBarTextRenderDiagnostics *text_diagnostics,
                            RasterFrameRenderTiming      *timing) const
{
    const auto started = SteadyClock::now();
    auto       base    = render_base(source, composition, timing);
    if (!base.succeeded()) {
        return base;
    }
    auto rendered =
        render_content(std::move(base.value()), source, composition, text_diagnostics, timing);
    if (timing != nullptr) {
        timing->other_microseconds = 0;
        const auto elapsed         = elapsed_microseconds(started);
        const auto accounted       = accounted_render_microseconds(*timing);
        timing->other_microseconds = elapsed > accounted ? elapsed - accounted : 0U;
    }
    return rendered;
}

ImageResult<DecodedImage> RasterFrameRenderer::render_base(const DecodedImage          &source,
                                                           const NativeCompositionPlan &composition,
                                                           RasterFrameRenderTiming     *timing,
                                                           BlurredBackgroundWorkCache  *blur_cache) const
{
    if (timing != nullptr) {
        *timing = {};
    }
    const auto render_started = SteadyClock::now();
    ImageError validation_error;
    if (!validate_render_input(source, composition, validation_error)) {
        return ImageRenderResult::failure(std::move(validation_error));
    }

    try {
        const auto &layout      = composition.layout;
        const auto  crop_window = resolve_crop_window(source.pixels(), composition.photo);
        const std::optional<NativeNormalizedCropRect> normalized_crop =
            (composition.photo.has_value() && composition.photo->source_crop.has_value())
                ? std::optional<NativeNormalizedCropRect>(
                      normalize_crop_rect(*composition.photo->source_crop))
                : std::nullopt;
        if (timing != nullptr) {
            const auto cropped_w = static_cast<std::uint64_t>(crop_window.max_x - crop_window.min_x + 1);
            const auto cropped_h = static_cast<std::uint64_t>(crop_window.max_y - crop_window.min_y + 1);
            const auto bytes_per_pixel =
                static_cast<std::uint64_t>(source.pixels().format_info().bytes_per_pixel);
            timing->diagnostics = RasterFrameRenderDiagnostics{
                .source_placement_mode = (source.pixels().format_info().has_alpha
                                          || (composition.photo.has_value()
                                              && composition.photo->corner_radius_px > 0.0))
                                             ? SourcePlacementMode::Composite
                                             : SourcePlacementMode::Copy,
                .source_format         = source.pixels().format(),
                .destination_format    = source.pixels().format(),
                .source_pixels         = cropped_w * cropped_h,
                .source_bytes_processed = cropped_w * bytes_per_pixel * cropped_h,
            };
        }

        const auto   canvas_allocate_started = SteadyClock::now();
        PixelBuffer  destination_pixels(static_cast<std::size_t>(layout.canvas_size.width),
                                       static_cast<std::size_t>(layout.canvas_size.height),
                                       source.pixels().format());
        DecodedImage destination(
            std::move(destination_pixels), source.source_format(), source.color_profile());
        if (timing != nullptr) {
            timing->canvas_allocate_microseconds = elapsed_microseconds(canvas_allocate_started);
        }

        const auto canvas_clear_started = SteadyClock::now();
        const auto initialize_result    = source.pixels().format_info().has_alpha
                                              ? clear_transparent_canvas(destination)
                                              : fill_opaque_white_canvas(destination);
        if (timing != nullptr) {
            timing->canvas_clear_microseconds = elapsed_microseconds(canvas_clear_started);
        }
        if (!initialize_result.succeeded()) {
            return ImageRenderResult::failure(initialize_result.error());
        }

        if (composition.background.solid_color.has_value()) {
            const auto solid_result =
                draw_solid_rectangle(destination,
                                     PixelRect{.x      = 0,
                                               .y      = 0,
                                               .width  = layout.canvas_size.width,
                                               .height = layout.canvas_size.height},
                                     to_srgb_color(*composition.background.solid_color));
            if (!solid_result.succeeded()) {
                return ImageRenderResult::failure(solid_result.error());
            }
        }

        if (composition.viewport.has_value()) {
            const auto &viewport = *composition.viewport;
            if (composition.background.mode == NativeBackgroundMode::Image) {
                const auto opaque_region =
                    viewport_opaque_photo_interior(source, composition, viewport);
                const auto bg_result = render_viewport_image_background(
                    destination,
                    source,
                    viewport,
                    crop_window,
                    normalized_crop,
                    composition.background.blur_intensity,
                    opaque_region.has_value() ? &*opaque_region : nullptr,
                    timing,
                    blur_cache);
                if (!bg_result.succeeded()) {
                    return ImageRenderResult::failure(bg_result.error());
                }
            }

            if (composition.background.mode == NativeBackgroundMode::Image
                && source.pixels().format_info().has_alpha && !composition.photo.has_value()) {
                const auto p_left = viewport.photo_bounds_px.x - viewport.origin_x_px;
                const auto p_top  = viewport.photo_bounds_px.y - viewport.origin_y_px;
                const auto out_w  = static_cast<std::int64_t>(viewport.output_size.width);
                const auto out_h  = static_cast<std::int64_t>(viewport.output_size.height);
                const auto vx0 =
                    std::clamp<std::int64_t>(static_cast<std::int64_t>(std::floor(p_left)), 0, out_w);
                const auto vy0 =
                    std::clamp<std::int64_t>(static_cast<std::int64_t>(std::floor(p_top)), 0, out_h);
                const auto vx1 = std::clamp<std::int64_t>(
                    static_cast<std::int64_t>(std::ceil(p_left + viewport.photo_bounds_px.width)),
                    0,
                    out_w);
                const auto vy1 = std::clamp<std::int64_t>(
                    static_cast<std::int64_t>(std::ceil(p_top + viewport.photo_bounds_px.height)),
                    0,
                    out_h);
                if (vx1 > vx0 && vy1 > vy0) {
                    const auto clear_result = clear_transparent_region(
                        destination,
                        PixelRect{
                            .x      = vx0,
                            .y      = vy0,
                            .width  = static_cast<std::uint32_t>(vx1 - vx0),
                            .height = static_cast<std::uint32_t>(vy1 - vy0),
                        });
                    if (!clear_result.succeeded()) {
                        return ImageRenderResult::failure(clear_result.error());
                    }
                }
            }

            const auto source_place_started =
                timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
            const auto photo_result =
                render_viewport_photo(destination, source, composition, viewport, crop_window, timing);
            if (timing != nullptr) {
                timing->source_place_microseconds = elapsed_microseconds(source_place_started);
            }
            if (!photo_result.succeeded()) {
                return ImageRenderResult::failure(photo_result.error());
            }

            const std::array<const ResolvedFrameSide *, 4> structural_sides{
                &layout.top,
                &layout.right,
                &layout.bottom,
                &layout.left,
            };
            const auto border_render_started =
                timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
            for (const auto *side : structural_sides) {
                const auto side_result = render_structural_side(destination, *side, composition);
                if (!side_result.succeeded()) {
                    return ImageRenderResult::failure(side_result.error());
                }
            }
            if (timing != nullptr) {
                timing->border_render_microseconds = elapsed_microseconds(border_render_started);
            }

            const auto shadow_started =
                timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
            const auto shadow_result = render_viewport_shadow(
                destination,
                viewport,
                composition.background.shadow_intensity,
                composition.photo.has_value() ? composition.photo->corner_radius_px : 0.0);
            if (timing != nullptr
                && composition.background.shadow_intensity
                       > std::numeric_limits<double>::epsilon()) {
                timing->shadow_microseconds = elapsed_microseconds(shadow_started);
            }
            if (!shadow_result.succeeded()) {
                return ImageRenderResult::failure(shadow_result.error());
            }

            if (timing != nullptr) {
                const auto elapsed         = elapsed_microseconds(render_started);
                const auto accounted       = accounted_render_microseconds(*timing);
                timing->other_microseconds = elapsed > accounted ? elapsed - accounted : 0U;
            }
            return ImageRenderResult::success(std::move(destination));
        }

        if (composition.background.mode == NativeBackgroundMode::Image) {
            const auto background_cover_started = SteadyClock::now();
            const auto background_result =
                fill_sampled_background(destination, source, crop_window);
            if (timing != nullptr) {
                timing->background_cover_microseconds =
                    elapsed_microseconds(background_cover_started);
            }
            if (!background_result.succeeded()) {
                return ImageRenderResult::failure(background_result.error());
            }

            const auto background_blur_started = SteadyClock::now();
            const auto opaque_region = opaque_photo_interior(source, composition, crop_window);
            const auto blur_result =
                blur_background(destination,
                                layout.canvas_size,
                                composition.background.blur_intensity,
                                opaque_region.has_value() ? &*opaque_region : nullptr,
                                timing);
            if (timing != nullptr) {
                timing->background_blur_microseconds =
                    elapsed_microseconds(background_blur_started);
            }
            if (!blur_result.succeeded()) {
                return ImageRenderResult::failure(blur_result.error());
            }
        }

        if (composition.background.mode == NativeBackgroundMode::Image
            && source.pixels().format_info().has_alpha && !composition.photo.has_value()) {
            const auto clear_result = clear_transparent_region(destination, layout.image_bounds);
            if (!clear_result.succeeded()) {
                return ImageRenderResult::failure(clear_result.error());
            }
        }

        const auto source_place_started = SteadyClock::now();
        const auto corner_radius =
            composition.photo.has_value() ? composition.photo->corner_radius_px : 0.0;
        const auto exact_crop = try_exact_integer_crop(
            source.pixels(), crop_window, layout.image_bounds.width, layout.image_bounds.height);
        const bool is_full_source_rect =
            exact_crop.has_value() && exact_crop->x == 0 && exact_crop->y == 0
            && exact_crop->width == source.pixels().width()
            && exact_crop->height == source.pixels().height();

        ImageResult<void> source_result = ImageResult<void>::success();
        if (!source.pixels().format_info().has_alpha && corner_radius <= 0.0
            && exact_crop.has_value()) {
            source_result =
                copy_opaque_source_rect(destination,
                                        source,
                                        exact_crop->x,
                                        exact_crop->y,
                                        exact_crop->width,
                                        exact_crop->height,
                                        static_cast<std::size_t>(layout.image_bounds.x),
                                        static_cast<std::size_t>(layout.image_bounds.y));
        } else {
            std::optional<DecodedImage> photo_layer;
            const DecodedImage         *foreground = &source;
            if (composition.photo.has_value() && (!is_full_source_rect || corner_radius > 0.0)) {
                const auto photo_started =
                    timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
                photo_layer.emplace(prepare_photo_layer(
                    source, layout.image_bounds, *composition.photo, crop_window));
                foreground = &*photo_layer;
                if (timing != nullptr) {
                    timing->photo_prepare_microseconds = elapsed_microseconds(photo_started);
                }
            }
            source_result =
                foreground->pixels().format_info().has_alpha
                    ? ColorManagedCompositor::composite(
                          destination,
                          *foreground,
                          layout.image_bounds.x,
                          layout.image_bounds.y,
                          ColorRenderingIntent::RelativeColorimetric,
                          timing != nullptr ? &timing->photo_composite : nullptr)
                    : copy_opaque_source(destination,
                                         *foreground,
                                         static_cast<std::size_t>(layout.image_bounds.x),
                                         static_cast<std::size_t>(layout.image_bounds.y));
        }
        if (timing != nullptr) {
            timing->source_place_microseconds = elapsed_microseconds(source_place_started);
        }
        if (!source_result.succeeded()) {
            return ImageRenderResult::failure(source_result.error());
        }

        const std::array<const ResolvedFrameSide *, 4> structural_sides{
            &layout.top,
            &layout.right,
            &layout.bottom,
            &layout.left,
        };
        const auto border_render_started = SteadyClock::now();
        for (const auto *side : structural_sides) {
            const auto side_result = render_structural_side(destination, *side, composition);
            if (!side_result.succeeded()) {
                return ImageRenderResult::failure(side_result.error());
            }
        }
        if (timing != nullptr) {
            timing->border_render_microseconds = elapsed_microseconds(border_render_started);
        }

        const auto shadow_started = SteadyClock::now();
        const auto shadow_result  = render_background_shadow(
            destination,
            layout.image_bounds,
            composition.background.shadow_intensity,
            composition.photo.has_value() ? composition.photo->corner_radius_px : 0.0);
        if (timing != nullptr
            && composition.background.shadow_intensity > std::numeric_limits<double>::epsilon()) {
            timing->shadow_microseconds = elapsed_microseconds(shadow_started);
        }
        if (!shadow_result.succeeded()) {
            return ImageRenderResult::failure(shadow_result.error());
        }

        if (timing != nullptr) {
            const auto elapsed         = elapsed_microseconds(render_started);
            const auto accounted       = accounted_render_microseconds(*timing);
            timing->other_microseconds = elapsed > accounted ? elapsed - accounted : 0U;
        }

        return ImageRenderResult::success(std::move(destination));
    } catch (const std::bad_alloc &) {
        return make_failure(ImageErrorCode::CompositeFailed,
                            "Raster frame rendering could not allocate its destination canvas.");
    } catch (const std::exception &) {
        return make_failure(ImageErrorCode::CompositeFailed,
                            "Raster frame rendering could not construct the destination canvas.");
    }
}

ImageResult<DecodedImage>
RasterFrameRenderer::render_content(DecodedImage                  destination,
                                    const DecodedImage           &source,
                                    const NativeCompositionPlan  &composition,
                                    InfoBarTextRenderDiagnostics *text_diagnostics,
                                    RasterFrameRenderTiming      *timing) const
{
    const auto content_started = timing != nullptr ? SteadyClock::now() : SteadyClock::time_point{};
    ImageError validation_error;
    if (!validate_render_input(source, composition, validation_error)) {
        return ImageRenderResult::failure(std::move(validation_error));
    }
    if (!has_valid_pixel_storage(destination.pixels())
        || destination.pixels().width() != composition.layout.canvas_size.width
        || destination.pixels().height() != composition.layout.canvas_size.height
        || destination.pixels().format() != source.pixels().format()) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "The prepared frame base does not match the composition.");
    }
    try {
        const auto content_targets    = find_info_bar_content_targets(composition);
        const auto has_raster_content = std::any_of(
            content_targets.begin(), content_targets.end(), [](const NativeInfoBarPlan *target) {
                return contains_raster_items(*target);
            });
        if (has_raster_content) {
            InfoBarTextRenderDiagnostics discarded_diagnostics;
            auto                        &diagnostics =
                text_diagnostics == nullptr ? discarded_diagnostics : *text_diagnostics;
            const auto requires_text_renderer =
                std::any_of(content_targets.begin(),
                            content_targets.end(),
                            [](const NativeInfoBarPlan *target) {
                                return contains_text_raster_items(*target);
                            });
            std::optional<InfoBarTextRenderer> text_renderer;
            if (requires_text_renderer) {
                auto created = InfoBarTextRenderer::create();
                if (!created.succeeded()) {
                    return ImageRenderResult::failure(created.error());
                }

                text_renderer = std::move(created.value());
            }
            for (const auto *target : content_targets) {
                if (!contains_raster_items(*target)) {
                    continue;
                }

                const auto content_result =
                    render_info_bar_items(destination,
                                          *target,
                                          text_renderer.has_value() ? &*text_renderer : nullptr,
                                          diagnostics,
                                          timing);
                if (!content_result.succeeded()) {
                    return ImageRenderResult::failure(content_result.error());
                }
            }
        }

        if (timing != nullptr) {
            timing->content_render_microseconds = elapsed_microseconds(content_started);
        }
        return ImageRenderResult::success(std::move(destination));
    } catch (const std::bad_alloc &) {
        return make_failure(ImageErrorCode::CompositeFailed,
                            "Frame content rendering could not allocate its working buffers.");
    } catch (const std::exception &) {
        return make_failure(ImageErrorCode::CompositeFailed, "Frame content rendering failed.");
    }
}

ImageResult<DecodedImage> prepare_for_jpeg(const DecodedImage &image)
{
    if (!has_valid_pixel_storage(image.pixels())) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "JPEG preparation requires a non-empty, valid source pixel buffer.");
    }

    try {
        PixelBuffer prepared_pixels(
            image.pixels().width(), image.pixels().height(), PixelFormat::Rgb8);
        DecodedImage prepared(std::move(prepared_pixels), ImageFormat::Jpeg, image.color_profile());

        if (image.pixels().format() == PixelFormat::Rgb8) {
            const auto copy_result = copy_opaque_source(prepared, image, 0, 0);
            if (!copy_result.succeeded()) {
                return ImageRenderResult::failure(copy_result.error());
            }
        } else {
            const auto white_result = fill_opaque_white_canvas(prepared);
            if (!white_result.succeeded()) {
                return ImageRenderResult::failure(white_result.error());
            }

            const auto composite_result = ColorManagedCompositor::composite(prepared, image, 0, 0);
            if (!composite_result.succeeded()) {
                return ImageRenderResult::failure(composite_result.error());
            }
        }

        return ImageRenderResult::success(std::move(prepared));
    } catch (const std::bad_alloc &) {
        return make_failure(ImageErrorCode::CompositeFailed,
                            "JPEG preparation could not allocate its RGB8 destination image.");
    } catch (const std::exception &) {
        return make_failure(ImageErrorCode::CompositeFailed,
                            "JPEG preparation could not create its RGB8 destination image.");
    }
}

} // namespace watermark::core
