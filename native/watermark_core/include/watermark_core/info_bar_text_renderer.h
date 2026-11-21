#pragma once

#include <cstdint>
#include <memory>
#include <string>
#include <vector>

#include "watermark_core/decoded_image.h"
#include "watermark_core/image_error.h"
#include "watermark_core/native_render_request.h"

namespace watermark::core {

enum class TextRenderWarningCode : std::uint32_t {
    MissingGlyph,
};

/// <summary>
/// A non-fatal diagnostic for legacy items without explicit fallback queues.
/// Such items retain the requested face's .notdef glyph. Configured queues
/// resolve missing clusters or fail, and never discover system fonts.
/// </summary>
struct TextRenderWarning {
    TextRenderWarningCode code;
    std::string           item_id;
    std::string           message;
};

/// The actual face selected for missing text clusters. Text from the same
/// item and fallback face is combined in logical order for a compact report.
struct TextFontFallback {
    std::string  item_id;
    std::string  text;
    std::string  font_path;
    std::int32_t font_face_index = 0;
};

struct InfoBarTextRenderDiagnostics {
    std::vector<TextRenderWarning> warnings;
    std::vector<TextFontFallback>  fallbacks;
};

/// <summary>
/// Optional per-item timings for the final text renderer. Shaping, font
/// selection, and final metrics are reported as measurement work; the two
/// later fields split FreeType bitmap generation from color-managed compositing.
/// </summary>
struct InfoBarTextRenderTiming {
    std::uint64_t measurement_microseconds   = 0;
    std::uint64_t rasterization_microseconds = 0;
    std::uint64_t composite_microseconds     = 0;
};

/// <summary>
/// Metrics obtained from the actual shaped glyph sequence. These values stay
/// in final native pixels and are intentionally exposed for deterministic
/// native tests and rendering diagnostics; no caller may estimate them from
/// character count or fontSizePx.
/// </summary>
struct TextMeasurement {
    double        advance_width_px;
    double        ascender_px;
    double        descender_px;
    double        line_height_px;
    std::uint32_t glyph_count;
    bool          has_ink;
    double        ink_left_px;
    double        ink_top_px;
    double        ink_right_px;
    double        ink_bottom_px;
};

/// <summary>
/// Per-render text orchestrator. It uses HarfBuzz for shaping, FreeType for
/// metrics and grayscale glyph coverage, and ColorManagedCompositor for the
/// final color-managed source-over operation. Grid geometry is never resolved
/// here: Managed Contract v8 supplies final bounds and clip bounds.
/// </summary>
class InfoBarTextRenderer final {
public:
    [[nodiscard]] static ImageResult<InfoBarTextRenderer> create();

    ~InfoBarTextRenderer();

    InfoBarTextRenderer(const InfoBarTextRenderer &)            = delete;
    InfoBarTextRenderer &operator=(const InfoBarTextRenderer &) = delete;
    InfoBarTextRenderer(InfoBarTextRenderer &&) noexcept;
    InfoBarTextRenderer &operator=(InfoBarTextRenderer &&) noexcept;

    /// <summary>
    /// Shapes one final Native Text Item and returns its actual font metrics.
    /// This does not resolve Grid placement or draw pixels.
    /// </summary>
    [[nodiscard]] ImageResult<TextMeasurement> measure(const NativeTextInfoBarItem  &item,
                                                       InfoBarTextRenderDiagnostics &diagnostics);

    /// <summary>
    /// Rasterizes one Text Item at its final Managed-resolved bounds. It does
    /// not inspect InfoBar rows, columns, order, gaps, or placement geometry.
    /// </summary>
    [[nodiscard]] ImageResult<void> render(DecodedImage                 &destination,
                                           const NativeTextInfoBarItem  &item,
                                           InfoBarTextRenderDiagnostics &diagnostics,
                                           InfoBarTextRenderTiming      *timing = nullptr);

private:
    class Impl;

    explicit InfoBarTextRenderer(std::unique_ptr<Impl> implementation) noexcept;

    std::unique_ptr<Impl> _implementation;
};

} // namespace watermark::core
