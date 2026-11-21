#pragma once

#include <cstddef>
#include <cstdint>
#include <optional>
#include <vector>

#include "watermark_core/image_format.h"
#include "watermark_core/pixel_buffer.h"

namespace watermark::core {

/// <summary>
/// Raw ICC profile bytes associated with decoded or prepared pixels. Phase 8.6.1
/// validates RGB image profiles at codec/color-management boundaries; this value
/// type remains byte-owning so image data does not depend on a codec allocation.
/// </summary>
struct ColorProfile {
    std::vector<std::byte> icc_data;
};

/// <summary>
/// Categories of opaque metadata blocks that a future codec may preserve.
/// </summary>
enum class MetadataBlockKind : std::uint32_t {
    Exif,
    Iptc,
    Xmp,
};

/// <summary>
/// A single opaque metadata payload. Its bytes are not parsed by the image core.
/// </summary>
struct MetadataBlock {
    MetadataBlockKind      kind;
    std::vector<std::byte> data;
};

/// <summary>
/// Zero or more opaque EXIF, IPTC, or XMP payloads owned by a decoded image.
/// </summary>
struct MetadataBundle {
    std::vector<MetadataBlock> blocks;
};

/// <summary>
/// A mutable decoded raster plus source-container and opaque ancillary data.
/// PixelBuffer expresses sample values only; ColorProfile expresses color interpretation.
/// </summary>
class DecodedImage {
public:
    DecodedImage(PixelBuffer                 pixels,
                 ImageFormat                 source_format,
                 std::optional<ColorProfile> color_profile = std::nullopt,
                 MetadataBundle              metadata      = {});

    ~DecodedImage() = default;

    DecodedImage(const DecodedImage &)            = delete;
    DecodedImage &operator=(const DecodedImage &) = delete;

    DecodedImage(DecodedImage &&other) noexcept            = default;
    DecodedImage &operator=(DecodedImage &&other) noexcept = default;

    [[nodiscard]] PixelBuffer                       &pixels() noexcept;
    [[nodiscard]] const PixelBuffer                 &pixels() const noexcept;
    [[nodiscard]] ImageFormat                        source_format() const noexcept;
    [[nodiscard]] const std::optional<ColorProfile> &color_profile() const noexcept;
    [[nodiscard]] const MetadataBundle              &metadata() const noexcept;

private:
    PixelBuffer                 _pixels;
    ImageFormat                 _source_format;
    std::optional<ColorProfile> _color_profile;
    MetadataBundle              _metadata;
};

} // namespace watermark::core
