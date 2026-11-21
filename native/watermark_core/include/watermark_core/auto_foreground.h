#pragma once

#include <span>

#include "watermark_core/decoded_image.h"
#include "watermark_core/image_error.h"
#include "watermark_core/native_render_request.h"

namespace watermark::core {

/// <summary>
/// Samples all visible automatic content before painting any watermark. The
/// complete output shares one candidate; explicit colors are preserved.
/// </summary>
[[nodiscard]] ImageResult<std::vector<NativeInfoBarPlan>>
resolve_auto_foreground(const DecodedImage                       &background,
                        std::span<const NativeInfoBarPlan *const> info_bars,
                        const NativeForegroundPalette            &palette);

[[nodiscard]] ImageResult<NativeInfoBarPlan>
resolve_auto_foreground(const DecodedImage            &background,
                        const NativeInfoBarPlan       &info_bar,
                        const NativeForegroundPalette &palette);

} // namespace watermark::core
