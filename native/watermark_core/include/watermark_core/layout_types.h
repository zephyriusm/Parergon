#pragma once

#include <cstdint>
#include <optional>
#include <string>
#include <vector>

#include "watermark_core/color_compositor.h"

namespace watermark::core {

/// <summary>
/// The structural role occupied by one frame side.
/// </summary>
enum class FrameSideType : std::uint32_t {
    Border,
    InfoBar,
    None,
};

struct PixelSize {
    std::uint32_t width  = 0;
    std::uint32_t height = 0;
};

/// <summary>
/// A logical pixel rectangle. Coordinates are signed because template-defined
/// overlays may intentionally extend beyond the canvas; frame and image bounds
/// remain non-negative in every successful layout.
/// </summary>
struct PixelRect {
    std::int64_t  x      = 0;
    std::int64_t  y      = 0;
    std::uint32_t width  = 0;
    std::uint32_t height = 0;
};

/// <summary>
/// A frame side from the managed final-pixel composition plan. It intentionally
/// contains no template percentage, reference axis, or visual-scale input.
/// </summary>
struct ResolvedFrameSide {
    FrameSideType                type = FrameSideType::None;
    PixelRect                    bounds;
    std::optional<SrgbRgbaColor> color;
    std::optional<std::string>   info_bar_id;
};

/// <summary>
/// A managed-resolved information-bar overlay placement. Its bounds may extend
/// beyond the canvas; native performs no anchor or percentage calculation.
/// </summary>
struct ResolvedOverlay {
    std::string                id;
    PixelRect                  bounds;
    std::optional<std::string> info_bar_id;
};

/// <summary>
/// The pixel-only geometry consumed by a later raster renderer.
/// </summary>
struct ResolvedLayout {
    PixelSize                    canvas_size;
    PixelRect                    image_bounds;
    ResolvedFrameSide            top;
    ResolvedFrameSide            right;
    ResolvedFrameSide            bottom;
    ResolvedFrameSide            left;
    std::vector<ResolvedOverlay> overlays;
};

} // namespace watermark::core
