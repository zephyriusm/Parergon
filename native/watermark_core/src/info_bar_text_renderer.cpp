#include "watermark_core/info_bar_text_renderer.h"

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <limits>
#include <map>
#include <memory>
#include <new>
#include <string>
#include <utility>
#include <vector>

#include <ft2build.h>
#include FT_FREETYPE_H
#include FT_OUTLINE_H
#include FT_SYNTHESIS_H

#include <hb-ft.h>
#include <hb.h>

#include "watermark_core/color_compositor.h"
#include "watermark_core/pixel_buffer.h"

namespace watermark::core {
namespace {

using VoidImageResult = ImageResult<void>;
using SteadyClock = std::chrono::steady_clock;

[[nodiscard]] std::uint64_t elapsed_microseconds(
    SteadyClock::time_point started,
    SteadyClock::time_point completed = SteadyClock::now()) noexcept {
    return static_cast<std::uint64_t>(
        std::chrono::duration_cast<std::chrono::microseconds>(completed - started).count());
}

[[nodiscard]] VoidImageResult make_failure(ImageErrorCode code, std::string message) {
    return VoidImageResult::failure(ImageError {
        .code = code,
        .message = std::move(message),
    });
}

template <typename TValue>
[[nodiscard]] ImageResult<TValue> make_failure(ImageErrorCode code, std::string message) {
    return ImageResult<TValue>::failure(ImageError {
        .code = code,
        .message = std::move(message),
    });
}

[[nodiscard]] bool is_finite_positive(double value) noexcept {
    return std::isfinite(value) && value > 0.0;
}

[[nodiscard]] bool is_finite_nonnegative(double value) noexcept {
    return std::isfinite(value) && value >= 0.0;
}

[[nodiscard]] bool try_floor_to_int64(double value, std::int64_t& result) noexcept {
    if (!std::isfinite(value)) {
        return false;
    }

    const auto floored = std::floor(value);
    if (floored < static_cast<double>(std::numeric_limits<std::int64_t>::min())
        || floored > static_cast<double>(std::numeric_limits<std::int64_t>::max())) {
        return false;
    }

    result = static_cast<std::int64_t>(floored);
    return true;
}

[[nodiscard]] bool try_ceil_to_int64(double value, std::int64_t& result) noexcept {
    if (!std::isfinite(value)) {
        return false;
    }

    const auto ceiled = std::ceil(value);
    if (ceiled < static_cast<double>(std::numeric_limits<std::int64_t>::min())
        || ceiled > static_cast<double>(std::numeric_limits<std::int64_t>::max())) {
        return false;
    }

    result = static_cast<std::int64_t>(ceiled);
    return true;
}

[[nodiscard]] bool try_add_int64(
    std::int64_t left,
    std::size_t right,
    std::int64_t& result) noexcept {
    if (right > static_cast<std::size_t>(std::numeric_limits<std::int64_t>::max())
        || left > std::numeric_limits<std::int64_t>::max() - static_cast<std::int64_t>(right)) {
        return false;
    }

    result = left + static_cast<std::int64_t>(right);
    return true;
}

[[nodiscard]] double interval_coverage(
    std::int64_t pixel_start,
    double clip_start,
    double clip_end) noexcept {
    const auto pixel_end = static_cast<double>(pixel_start) + 1.0;
    const auto overlap = std::min(pixel_end, clip_end)
        - std::max(static_cast<double>(pixel_start), clip_start);
    return std::clamp(overlap, 0.0, 1.0);
}

[[nodiscard]] bool has_line_break(const std::string& value) noexcept {
    return value.find('\r') != std::string::npos || value.find('\n') != std::string::npos;
}

[[nodiscard]] std::filesystem::path path_from_utf8(const std::string& value) {
    std::u8string utf8_path;
    utf8_path.reserve(value.size());
    for (const unsigned char byte : value) {
        utf8_path.push_back(static_cast<char8_t>(byte));
    }

    return std::filesystem::path(utf8_path);
}

[[nodiscard]] VoidImageResult apply_synthetic_style(FT_GlyphSlot glyph, const NativeTextInfoBarItem& item) {
    if (item.synthetic_bold) {
        if (glyph->format != FT_GLYPH_FORMAT_OUTLINE) {
            return make_failure(ImageErrorCode::UnsupportedFont,
                "Synthetic bold requires a scalable glyph outline.");
        }
        if (glyph->outline.n_points != 0) {
            // Keep HarfBuzz advances and positioned marks intact, especially
            // for connected scripts. Managed reserves the resulting ink bounds.
            const auto strength = std::max<FT_Pos>(1,
                static_cast<FT_Pos>(std::llround(item.font_size_px * 64.0 / 48.0)));
            if (FT_Outline_EmboldenXY(&glyph->outline, strength, strength) != 0) {
                return make_failure(ImageErrorCode::RasterizationFailed,
                    "FreeType could not embolden the glyph outline.");
            }
        }
    }
    if (item.synthetic_italic) {
        FT_GlyphSlot_Oblique(glyph);
    }
    return VoidImageResult::success();
}

}  // namespace

class InfoBarTextRenderer::Impl {
public:
    struct FaceEntry {
        std::vector<FT_Byte> bytes;
        FT_Face face = nullptr;
        hb_font_t* harfbuzz_font = nullptr;

        ~FaceEntry() {
            if (harfbuzz_font != nullptr) {
                hb_font_destroy(harfbuzz_font);
                harfbuzz_font = nullptr;
            }

            if (face != nullptr) {
                FT_Done_Face(face);
                face = nullptr;
            }
        }

        FaceEntry() = default;
        FaceEntry(const FaceEntry&) = delete;
        FaceEntry& operator=(const FaceEntry&) = delete;
    };

    struct GlyphPosition {
        std::uint32_t glyph_id = 0;
        hb_position_t x_advance = 0;
        hb_position_t y_advance = 0;
        hb_position_t x_offset = 0;
        hb_position_t y_offset = 0;
    };

    struct PreparedTextRun {
        FaceEntry* face = nullptr;
        const NativeTextInfoBarItem* item = nullptr;
        std::vector<GlyphPosition> glyphs;
        double advance_width_px = 0.0;
        double ascender_px = 0.0;
        double descender_px = 0.0;
        double line_height_px = 0.0;
    };

    struct RasterGlyph {
        std::int64_t x = 0;
        std::int64_t y = 0;
        std::size_t width = 0;
        std::size_t height = 0;
        std::vector<std::uint8_t> coverage;
    };

    struct InkBounds {
        bool has_ink = false;
        double left_px = 0.0;
        double top_px = 0.0;
        double right_px = 0.0;
        double bottom_px = 0.0;
    };

    explicit Impl(FT_Library library) noexcept
        : _library(library) {
    }

    ~Impl() {
        _faces.clear();
        if (_library != nullptr) {
            FT_Done_FreeType(_library);
            _library = nullptr;
        }
    }

    [[nodiscard]] ImageResult<PreparedTextRun> prepare(
        const NativeTextInfoBarItem& item,
        InfoBarTextRenderDiagnostics& diagnostics) {
        if (item.text.empty()) {
            return make_failure<PreparedTextRun>(
                ImageErrorCode::InvalidInput,
                "A text item cannot be empty after managed content resolution.");
        }

        if (has_line_break(item.text)) {
            return make_failure<PreparedTextRun>(
                ImageErrorCode::InvalidInput,
                "A text item must contain one logical line and cannot contain CR or LF characters.");
        }

        auto face = get_face(item.font_path, item.font_face_index);
        if (!face.succeeded()) {
            return make_failure<PreparedTextRun>(face.error().code, face.error().message);
        }

        const auto configure_result = configure_face(*face.value(), item.font_size_px);
        if (!configure_result.succeeded()) {
            return make_failure<PreparedTextRun>(
                configure_result.error().code,
                configure_result.error().message);
        }

        hb_buffer_t* buffer = hb_buffer_create();
        if (buffer == nullptr) {
            return make_failure<PreparedTextRun>(
                ImageErrorCode::ShapingFailed,
                "HarfBuzz could not allocate a shaping buffer.");
        }

        hb_buffer_add_utf8(
            buffer,
            item.text.data(),
            static_cast<int>(item.text.size()),
            0,
            static_cast<int>(item.text.size()));
        hb_buffer_guess_segment_properties(buffer);
        hb_shape(face.value()->harfbuzz_font, buffer, nullptr, 0);

        unsigned int glyph_count = 0;
        const auto* glyph_infos = hb_buffer_get_glyph_infos(buffer, &glyph_count);
        const auto* glyph_positions = hb_buffer_get_glyph_positions(buffer, &glyph_count);
        if (glyph_infos == nullptr || glyph_positions == nullptr || glyph_count == 0) {
            hb_buffer_destroy(buffer);
            return make_failure<PreparedTextRun>(
                ImageErrorCode::ShapingFailed,
                "HarfBuzz did not produce glyph positions for a non-empty Text Item.");
        }

        try {
            PreparedTextRun run {
                .face = face.value(),
                .item = &item,
                .glyphs = {},
            };
            run.glyphs.reserve(glyph_count);

            auto total_advance = 0.0;
            auto missing_glyph = false;
            for (unsigned int index = 0; index < glyph_count; ++index) {
                run.glyphs.push_back(GlyphPosition {
                    .glyph_id = glyph_infos[index].codepoint,
                    .x_advance = glyph_positions[index].x_advance,
                    .y_advance = glyph_positions[index].y_advance,
                    .x_offset = glyph_positions[index].x_offset,
                    .y_offset = glyph_positions[index].y_offset,
                });
                total_advance += static_cast<double>(glyph_positions[index].x_advance) / 64.0;
                missing_glyph = missing_glyph || glyph_infos[index].codepoint == 0;
            }
            hb_buffer_destroy(buffer);

            const auto metrics = face.value()->face->size->metrics;
            run.ascender_px = static_cast<double>(metrics.ascender) / 64.0;
            run.descender_px = static_cast<double>(metrics.descender) / 64.0;
            run.line_height_px = run.ascender_px - run.descender_px;
            run.advance_width_px = std::abs(total_advance);
            if (!is_finite_positive(run.advance_width_px)
                || !std::isfinite(run.ascender_px)
                || !std::isfinite(run.descender_px)
                || !is_finite_positive(run.line_height_px)) {
                return make_failure<PreparedTextRun>(
                    ImageErrorCode::UnsupportedFont,
                    "The selected font does not expose usable horizontal metrics.");
            }

            if (missing_glyph) {
                diagnostics.warnings.push_back(TextRenderWarning {
                    .code = TextRenderWarningCode::MissingGlyph,
                    .item_id = item.id,
                    .message = "One or more glyphs are missing from the selected font; rendering its .notdef glyph.",
                });
            }

            return ImageResult<PreparedTextRun>::success(std::move(run));
        } catch (const std::bad_alloc&) {
            hb_buffer_destroy(buffer);
            return make_failure<PreparedTextRun>(
                ImageErrorCode::ShapingFailed,
                "HarfBuzz glyph output could not be allocated.");
        }
    }

    [[nodiscard]] VoidImageResult draw(
        DecodedImage& destination,
        const PreparedTextRun& run,
        const NativeContentPixelRect& bounds,
        const NativeContentPixelRect& clip_bounds,
        InfoBarTextRenderTiming* timing) {
        const auto rasterization_started = SteadyClock::now();
        if (!std::isfinite(bounds.x)
            || !std::isfinite(bounds.y)
            || !is_finite_positive(bounds.width)
            || !is_finite_positive(bounds.height)
            || !std::isfinite(clip_bounds.x)
            || !std::isfinite(clip_bounds.y)
            || !is_finite_positive(clip_bounds.width)
            || !is_finite_positive(clip_bounds.height)) {
            return make_failure(
                ImageErrorCode::InvalidInput,
                "Resolved text bounds and clip bounds must be finite with positive dimensions.");
        }

        const auto configure_result = configure_face(*run.face, run.item->font_size_px);
        if (!configure_result.succeeded()) {
            return configure_result;
        }

        const auto baseline = bounds.y
            + ((bounds.height - run.line_height_px) / 2.0)
            + run.ascender_px;
        if (!std::isfinite(baseline)) {
            return make_failure(
                ImageErrorCode::RasterizationFailed,
                "The text baseline cannot be represented safely.");
        }

        auto glyphs = rasterize(run, bounds.x, baseline);
        if (timing != nullptr) {
            timing->rasterization_microseconds += elapsed_microseconds(rasterization_started);
        }
        if (!glyphs.succeeded()) {
            return make_failure(glyphs.error().code, glyphs.error().message);
        }

        const auto composite_started = SteadyClock::now();
        const auto result = composite_glyphs(destination, *run.item, glyphs.value(), clip_bounds);
        if (timing != nullptr) {
            timing->composite_microseconds += elapsed_microseconds(composite_started);
        }
        return result;
    }

    [[nodiscard]] ImageResult<InkBounds> measure_ink_bounds(
        const PreparedTextRun& run) const {
        auto glyphs = rasterize(run, 0.0, 0.0);
        if (!glyphs.succeeded()) {
            return make_failure<InkBounds>(glyphs.error().code, glyphs.error().message);
        }

        InkBounds bounds;
        auto left = std::numeric_limits<std::int64_t>::max();
        auto top = std::numeric_limits<std::int64_t>::max();
        auto right = std::numeric_limits<std::int64_t>::min();
        auto bottom = std::numeric_limits<std::int64_t>::min();
        for (const auto& glyph : glyphs.value()) {
            std::int64_t glyph_right = 0;
            std::int64_t glyph_bottom = 0;
            if (!try_add_int64(glyph.x, glyph.width, glyph_right)
                || !try_add_int64(glyph.y, glyph.height, glyph_bottom)) {
                return make_failure<InkBounds>(
                    ImageErrorCode::RasterizationFailed,
                    "The text ink bounds cannot be represented safely.");
            }

            left = std::min(left, glyph.x);
            top = std::min(top, glyph.y);
            right = std::max(right, glyph_right);
            bottom = std::max(bottom, glyph_bottom);
        }

        if (right <= left || bottom <= top) {
            return ImageResult<InkBounds>::success(bounds);
        }

        bounds.has_ink = true;
        bounds.left_px = static_cast<double>(left);
        bounds.top_px = static_cast<double>(top);
        bounds.right_px = static_cast<double>(right);
        bounds.bottom_px = static_cast<double>(bottom);
        return ImageResult<InkBounds>::success(bounds);
    }

private:
    [[nodiscard]] ImageResult<FaceEntry*> get_face(const std::string& font_path, std::int32_t font_face_index) {
        if (font_path.empty()) {
            return make_failure<FaceEntry*>(
                ImageErrorCode::FontOpenFailed,
                "A Text Item requires a resolved fontPath.");
        }

        if (font_face_index < 0) {
            return make_failure<FaceEntry*>(ImageErrorCode::InvalidInput, "Font face index must be nonnegative.");
        }

        const auto key = std::pair { font_path, font_face_index };
        const auto cached = _faces.find(key);
        if (cached != _faces.end()) {
            return ImageResult<FaceEntry*>::success(cached->second.get());
        }

        try {
            const auto resource_path = path_from_utf8(font_path);
            if (!resource_path.is_absolute()) {
                return make_failure<FaceEntry*>(
                    ImageErrorCode::FontOpenFailed,
                    "The resolved fontPath must be absolute and cannot depend on the Native working directory.");
            }

            std::ifstream input(resource_path, std::ios::binary | std::ios::ate);
            if (!input) {
                return make_failure<FaceEntry*>(
                    ImageErrorCode::FontOpenFailed,
                    "The resolved fontPath cannot be opened.");
            }

            const auto byte_count = input.tellg();
            if (byte_count <= 0
                || static_cast<std::uintmax_t>(byte_count)
                    > static_cast<std::uintmax_t>(std::numeric_limits<FT_Long>::max())
                || static_cast<std::uintmax_t>(byte_count)
                    > static_cast<std::uintmax_t>(std::numeric_limits<std::streamsize>::max())) {
                return make_failure<FaceEntry*>(
                    ImageErrorCode::FontOpenFailed,
                    "The resolved font resource is empty or too large to load.");
            }

            auto entry = std::make_unique<FaceEntry>();
            entry->bytes.resize(static_cast<std::size_t>(byte_count));
            input.seekg(0, std::ios::beg);
            input.read(
                reinterpret_cast<char*>(entry->bytes.data()),
                static_cast<std::streamsize>(entry->bytes.size()));
            if (!input) {
                return make_failure<FaceEntry*>(
                    ImageErrorCode::FontOpenFailed,
                    "The resolved font resource could not be read.");
            }

            const auto open_error = FT_New_Memory_Face(
                _library,
                entry->bytes.data(),
                static_cast<FT_Long>(entry->bytes.size()),
                font_face_index,
                &entry->face);
            if (open_error == FT_Err_Unknown_File_Format) {
                return make_failure<FaceEntry*>(
                    ImageErrorCode::UnsupportedFont,
                    "FreeType does not support the resolved font resource.");
            }
            if (open_error != 0 || entry->face == nullptr) {
                return make_failure<FaceEntry*>(
                    ImageErrorCode::FontOpenFailed,
                    "FreeType could not open the resolved font resource.");
            }
            if (!FT_IS_SCALABLE(entry->face)) {
                return make_failure<FaceEntry*>(
                    ImageErrorCode::UnsupportedFont,
                    "The resolved font resource is not a scalable TrueType or OpenType font.");
            }

            entry->harfbuzz_font = hb_ft_font_create_referenced(entry->face);
            if (entry->harfbuzz_font == nullptr) {
                return make_failure<FaceEntry*>(
                    ImageErrorCode::ShapingFailed,
                    "HarfBuzz could not create a font object for the resolved font resource.");
            }

            auto* result = entry.get();
            _faces.emplace(key, std::move(entry));
            return ImageResult<FaceEntry*>::success(result);
        } catch (const std::bad_alloc&) {
            return make_failure<FaceEntry*>(
                ImageErrorCode::FontOpenFailed,
                "Not enough memory to cache the resolved font resource.");
        } catch (const std::filesystem::filesystem_error&) {
            return make_failure<FaceEntry*>(
                ImageErrorCode::FontOpenFailed,
                "The resolved fontPath could not be interpreted.");
        }
    }

    [[nodiscard]] VoidImageResult configure_face(FaceEntry& entry, double font_size_px) const {
        if (!is_finite_positive(font_size_px)
            || font_size_px > static_cast<double>(std::numeric_limits<FT_F26Dot6>::max()) / 64.0) {
            return make_failure(
                ImageErrorCode::InvalidFontSize,
                "fontSizePx must be positive, finite, and representable by FreeType.");
        }

        const auto character_height = static_cast<FT_F26Dot6>(std::llround(font_size_px * 64.0));
        if (character_height <= 0) {
            return make_failure(
                ImageErrorCode::InvalidFontSize,
                "fontSizePx is too small to configure FreeType.");
        }

        if (FT_Set_Char_Size(entry.face, 0, character_height, 72, 72) != 0) {
            return make_failure(
                ImageErrorCode::InvalidFontSize,
                "FreeType rejected the requested final fontSizePx.");
        }

        hb_ft_font_changed(entry.harfbuzz_font);
        return VoidImageResult::success();
    }

    [[nodiscard]] ImageResult<std::vector<RasterGlyph>> rasterize(
        const PreparedTextRun& run,
        double initial_pen_x,
        double baseline_y) const {
        try {
            std::vector<RasterGlyph> glyphs;
            glyphs.reserve(run.glyphs.size());

            auto pen_x = initial_pen_x;
            auto pen_y = baseline_y;
            for (const auto& position : run.glyphs) {
                const auto load_error = FT_Load_Glyph(
                    run.face->face,
                    position.glyph_id,
                    FT_LOAD_DEFAULT | FT_LOAD_NO_BITMAP);
                if (load_error != 0) {
                    return make_failure<std::vector<RasterGlyph>>(
                        ImageErrorCode::RasterizationFailed,
                        "FreeType could not load a shaped glyph.");
                }

                // Reload before each transform: cached faces and HarfBuzz
                // fonts never retain synthesized outline state.
                const auto style_result = apply_synthetic_style(run.face->face->glyph, *run.item);
                if (!style_result.succeeded()) {
                    return make_failure<std::vector<RasterGlyph>>(
                        style_result.error().code, style_result.error().message);
                }
                const auto render_error = FT_Render_Glyph(run.face->face->glyph, FT_RENDER_MODE_NORMAL);
                if (render_error != 0) {
                    return make_failure<std::vector<RasterGlyph>>(
                        ImageErrorCode::RasterizationFailed,
                        "FreeType could not rasterize a shaped glyph.");
                }

                const auto& bitmap = run.face->face->glyph->bitmap;
                if (bitmap.width != 0 && bitmap.rows != 0) {
                    if (bitmap.pixel_mode != FT_PIXEL_MODE_GRAY
                        || bitmap.buffer == nullptr
                        || bitmap.pitch == 0) {
                        return make_failure<std::vector<RasterGlyph>>(
                            ImageErrorCode::RasterizationFailed,
                            "FreeType did not produce a grayscale glyph alpha bitmap.");
                    }

                    const auto glyph_left = pen_x
                        + (static_cast<double>(position.x_offset) / 64.0)
                        // Keep positioned marks aligned with FreeType's oblique outline.
                        + (run.item->synthetic_italic
                            ? static_cast<double>(position.y_offset) / 64.0 * (0x0366A / 65536.0) : 0.0)
                        + static_cast<double>(run.face->face->glyph->bitmap_left);
                    const auto glyph_top = pen_y
                        - (static_cast<double>(position.y_offset) / 64.0)
                        - static_cast<double>(run.face->face->glyph->bitmap_top);
                    RasterGlyph glyph {
                        .width = static_cast<std::size_t>(bitmap.width),
                        .height = static_cast<std::size_t>(bitmap.rows),
                        .coverage = {},
                    };
                    if (!try_floor_to_int64(glyph_left, glyph.x)
                        || !try_floor_to_int64(glyph_top, glyph.y)
                        || glyph.width > std::numeric_limits<std::size_t>::max() / glyph.height) {
                        return make_failure<std::vector<RasterGlyph>>(
                            ImageErrorCode::RasterizationFailed,
                            "The glyph bitmap bounds cannot be represented safely.");
                    }

                    glyph.coverage.resize(glyph.width * glyph.height);
                    const auto pitch = static_cast<std::ptrdiff_t>(bitmap.pitch);
                    const auto absolute_pitch = pitch < 0 ? -pitch : pitch;
                    if (absolute_pitch < static_cast<std::ptrdiff_t>(glyph.width)) {
                        return make_failure<std::vector<RasterGlyph>>(
                            ImageErrorCode::RasterizationFailed,
                            "FreeType returned an invalid glyph bitmap stride.");
                    }

                    for (std::size_t row = 0; row < glyph.height; ++row) {
                        const auto source_row = pitch > 0
                            ? bitmap.buffer + (row * static_cast<std::size_t>(pitch))
                            : bitmap.buffer + ((glyph.height - 1 - row)
                                * static_cast<std::size_t>(absolute_pitch));
                        std::copy_n(
                            source_row,
                            glyph.width,
                            glyph.coverage.begin() + static_cast<std::ptrdiff_t>(row * glyph.width));
                    }
                    glyphs.push_back(std::move(glyph));
                }

                pen_x += static_cast<double>(position.x_advance) / 64.0;
                pen_y -= static_cast<double>(position.y_advance) / 64.0;
                if (!std::isfinite(pen_x) || !std::isfinite(pen_y)) {
                    return make_failure<std::vector<RasterGlyph>>(
                        ImageErrorCode::RasterizationFailed,
                        "A shaped glyph position cannot be represented safely.");
                }
            }

            return ImageResult<std::vector<RasterGlyph>>::success(std::move(glyphs));
        } catch (const std::bad_alloc&) {
            return make_failure<std::vector<RasterGlyph>>(
                ImageErrorCode::RasterizationFailed,
                "Not enough memory to store glyph alpha bitmaps.");
        }
    }

    [[nodiscard]] VoidImageResult composite_glyphs(
        DecodedImage& destination,
        const NativeTextInfoBarItem& item,
        const std::vector<RasterGlyph>& glyphs,
        const NativeContentPixelRect& clip_bounds) const {
        if (glyphs.empty() || item.color.alpha == 0) {
            return VoidImageResult::success();
        }

        const auto canvas_width = static_cast<double>(destination.pixels().width());
        const auto canvas_height = static_cast<double>(destination.pixels().height());
        const auto clip_left = std::max(clip_bounds.x, 0.0);
        const auto clip_top = std::max(clip_bounds.y, 0.0);
        const auto clip_right = std::min(clip_bounds.x + clip_bounds.width, canvas_width);
        const auto clip_bottom = std::min(clip_bounds.y + clip_bounds.height, canvas_height);
        if (!std::isfinite(clip_right)
            || !std::isfinite(clip_bottom)
            || clip_right <= clip_left
            || clip_bottom <= clip_top) {
            return VoidImageResult::success();
        }

        std::int64_t clip_pixel_left = 0;
        std::int64_t clip_pixel_top = 0;
        std::int64_t clip_pixel_right = 0;
        std::int64_t clip_pixel_bottom = 0;
        if (!try_floor_to_int64(clip_left, clip_pixel_left)
            || !try_floor_to_int64(clip_top, clip_pixel_top)
            || !try_ceil_to_int64(clip_right, clip_pixel_right)
            || !try_ceil_to_int64(clip_bottom, clip_pixel_bottom)) {
            return make_failure(
                ImageErrorCode::RasterizationFailed,
                "The text clip bounds cannot be represented safely.");
        }

        auto layer_left = clip_pixel_right;
        auto layer_top = clip_pixel_bottom;
        auto layer_right = clip_pixel_left;
        auto layer_bottom = clip_pixel_top;
        for (const auto& glyph : glyphs) {
            std::int64_t glyph_right = 0;
            std::int64_t glyph_bottom = 0;
            if (!try_add_int64(glyph.x, glyph.width, glyph_right)
                || !try_add_int64(glyph.y, glyph.height, glyph_bottom)) {
                return make_failure(
                    ImageErrorCode::RasterizationFailed,
                    "The glyph bitmap bounds cannot be represented safely.");
            }

            const auto visible_left = std::max(glyph.x, clip_pixel_left);
            const auto visible_top = std::max(glyph.y, clip_pixel_top);
            const auto visible_right = std::min(glyph_right, clip_pixel_right);
            const auto visible_bottom = std::min(glyph_bottom, clip_pixel_bottom);
            if (visible_right <= visible_left || visible_bottom <= visible_top) {
                continue;
            }

            layer_left = std::min(layer_left, visible_left);
            layer_top = std::min(layer_top, visible_top);
            layer_right = std::max(layer_right, visible_right);
            layer_bottom = std::max(layer_bottom, visible_bottom);
        }

        if (layer_right <= layer_left || layer_bottom <= layer_top) {
            return VoidImageResult::success();
        }

        const auto layer_width = static_cast<std::size_t>(layer_right - layer_left);
        const auto layer_height = static_cast<std::size_t>(layer_bottom - layer_top);
        if (layer_width > std::numeric_limits<std::size_t>::max() / layer_height
            || layer_width > std::numeric_limits<std::size_t>::max() / 4
            || layer_height > std::numeric_limits<std::size_t>::max() / (layer_width * 4)) {
            return make_failure(
                ImageErrorCode::RasterizationFailed,
                "The clipped glyph alpha layer is too large to allocate safely.");
        }

        try {
            std::vector<std::uint8_t> alpha_mask(layer_width * layer_height, 0);
            for (const auto& glyph : glyphs) {
                for (std::size_t row = 0; row < glyph.height; ++row) {
                    const auto destination_y = glyph.y + static_cast<std::int64_t>(row);
                    if (destination_y < layer_top || destination_y >= layer_bottom) {
                        continue;
                    }

                    const auto vertical_coverage = interval_coverage(
                        destination_y,
                        clip_top,
                        clip_bottom);
                    if (vertical_coverage == 0.0) {
                        continue;
                    }

                    for (std::size_t column = 0; column < glyph.width; ++column) {
                        const auto glyph_coverage = glyph.coverage[(row * glyph.width) + column];
                        if (glyph_coverage == 0) {
                            continue;
                        }

                        const auto destination_x = glyph.x + static_cast<std::int64_t>(column);
                        if (destination_x < layer_left || destination_x >= layer_right) {
                            continue;
                        }

                        const auto horizontal_coverage = interval_coverage(
                            destination_x,
                            clip_left,
                            clip_right);
                        const auto source_alpha = (static_cast<double>(glyph_coverage) / 255.0)
                            * horizontal_coverage
                            * vertical_coverage;
                        if (source_alpha == 0.0) {
                            continue;
                        }

                        const auto mask_index = static_cast<std::size_t>(destination_y - layer_top)
                            * layer_width
                            + static_cast<std::size_t>(destination_x - layer_left);
                        const auto existing_alpha = static_cast<double>(alpha_mask[mask_index]) / 255.0;
                        const auto combined_alpha = source_alpha
                            + (existing_alpha * (1.0 - source_alpha));
                        alpha_mask[mask_index] = static_cast<std::uint8_t>(std::lround(
                            std::clamp(combined_alpha, 0.0, 1.0) * 255.0));
                    }
                }
            }

            PixelBuffer layer_pixels(layer_width, layer_height, PixelFormat::Rgba8);
            for (std::size_t row = 0; row < layer_height; ++row) {
                auto layer_row = layer_pixels.row(row);
                for (std::size_t column = 0; column < layer_width; ++column) {
                    const auto offset = column * 4;
                    const auto coverage = alpha_mask[(row * layer_width) + column];
                    const auto alpha = static_cast<std::uint8_t>(std::lround(
                        (static_cast<double>(coverage) / 255.0)
                        * (static_cast<double>(item.color.alpha) / 255.0)
                        * 255.0));
                    layer_row[offset] = std::byte { item.color.red };
                    layer_row[offset + 1] = std::byte { item.color.green };
                    layer_row[offset + 2] = std::byte { item.color.blue };
                    layer_row[offset + 3] = std::byte { alpha };
                }
            }

            DecodedImage source_layer(
                std::move(layer_pixels),
                ImageFormat::Png);
            return ColorManagedCompositor::composite(
                destination,
                source_layer,
                layer_left,
                layer_top);
        } catch (const std::bad_alloc&) {
            return make_failure(
                ImageErrorCode::RasterizationFailed,
                "Not enough memory to create the clipped glyph alpha layer.");
        } catch (const std::exception& exception) {
            return make_failure(
                ImageErrorCode::RasterizationFailed,
                std::string("Glyph alpha compositing failed: ") + exception.what());
        }
    }

    FT_Library _library = nullptr;
    std::map<std::pair<std::string, std::int32_t>, std::unique_ptr<FaceEntry>> _faces;
};

InfoBarTextRenderer::InfoBarTextRenderer(std::unique_ptr<Impl> implementation) noexcept
    : _implementation(std::move(implementation)) {
}

InfoBarTextRenderer::~InfoBarTextRenderer() = default;

InfoBarTextRenderer::InfoBarTextRenderer(InfoBarTextRenderer&&) noexcept = default;

InfoBarTextRenderer& InfoBarTextRenderer::operator=(InfoBarTextRenderer&&) noexcept = default;

ImageResult<InfoBarTextRenderer> InfoBarTextRenderer::create() {
    FT_Library library = nullptr;
    if (FT_Init_FreeType(&library) != 0 || library == nullptr) {
        return make_failure<InfoBarTextRenderer>(
            ImageErrorCode::FontOpenFailed,
            "FreeType could not initialize the text renderer.");
    }

    try {
        return ImageResult<InfoBarTextRenderer>::success(
            InfoBarTextRenderer(std::make_unique<Impl>(library)));
    } catch (const std::bad_alloc&) {
        FT_Done_FreeType(library);
        return make_failure<InfoBarTextRenderer>(
            ImageErrorCode::FontOpenFailed,
            "Not enough memory to initialize the text renderer.");
    }
}

ImageResult<TextMeasurement> InfoBarTextRenderer::measure(
    const NativeTextInfoBarItem& item,
    InfoBarTextRenderDiagnostics& diagnostics) {
    auto run = _implementation->prepare(item, diagnostics);
    if (!run.succeeded()) {
        return make_failure<TextMeasurement>(run.error().code, run.error().message);
    }

    auto ink_bounds = _implementation->measure_ink_bounds(run.value());
    if (!ink_bounds.succeeded()) {
        return make_failure<TextMeasurement>(ink_bounds.error().code, ink_bounds.error().message);
    }

    return ImageResult<TextMeasurement>::success(TextMeasurement {
        .advance_width_px = run.value().advance_width_px,
        .ascender_px = run.value().ascender_px,
        .descender_px = run.value().descender_px,
        .line_height_px = run.value().line_height_px,
        .glyph_count = static_cast<std::uint32_t>(run.value().glyphs.size()),
        .has_ink = ink_bounds.value().has_ink,
        .ink_left_px = ink_bounds.value().left_px,
        .ink_top_px = ink_bounds.value().top_px,
        .ink_right_px = ink_bounds.value().right_px,
        .ink_bottom_px = ink_bounds.value().bottom_px,
    });
}

ImageResult<void> InfoBarTextRenderer::render(
    DecodedImage& destination,
    const NativeTextInfoBarItem& item,
    InfoBarTextRenderDiagnostics& diagnostics,
    InfoBarTextRenderTiming* timing) {
    if (timing != nullptr) {
        *timing = {};
    }

    try {
        const auto measurement_started = SteadyClock::now();
        auto run = _implementation->prepare(item, diagnostics);
        if (timing != nullptr) {
            timing->measurement_microseconds = elapsed_microseconds(measurement_started);
        }
        if (!run.succeeded()) {
            return make_failure(run.error().code, run.error().message);
        }

        return _implementation->draw(destination, run.value(), item.bounds, item.clip_bounds, timing);
    } catch (const std::bad_alloc&) {
        return make_failure(
            ImageErrorCode::RasterizationFailed,
            "Not enough memory to rasterize the final Text Item.");
    }
}

}  // namespace watermark::core
