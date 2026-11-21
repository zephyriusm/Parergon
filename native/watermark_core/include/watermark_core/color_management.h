#pragma once

#include <cstddef>
#include <cstdint>
#include <memory>
#include <string>
#include <vector>

#include "watermark_core/decoded_image.h"
#include "watermark_core/image_error.h"
#include "watermark_core/pixel_buffer.h"

namespace watermark::core {

class ColorManagedCompositor;

/// <summary>
/// ICC rendering intent used when converting a decoration or raster from one
/// RGB color space to another. Relative colorimetric with black-point
/// compensation is the Phase 8.6 default.
/// </summary>
enum class ColorRenderingIntent : std::uint32_t {
    Perceptual,
    RelativeColorimetric,
    Saturation,
    AbsoluteColorimetric,
};

/// <summary>
/// A parametric RGB color space definition. transfer_gamma is the exponent
/// that maps encoded sample values to linear light. It is used to convert a
/// complete PNG gAMA/cHRM declaration into a validated ICC profile.
/// </summary>
struct RgbColorSpaceDefinition {
    double white_point_x;
    double white_point_y;
    double red_x;
    double red_y;
    double green_x;
    double green_y;
    double blue_x;
    double blue_y;
    double transfer_gamma;
};

/// <summary>
/// An owned, validated RGB ICC profile. The bytes may safely be embedded into
/// a JPEG or PNG only when output pixels are encoded in this profile.
/// </summary>
class RgbColorProfile final {
public:
    RgbColorProfile(const RgbColorProfile &)            = delete;
    RgbColorProfile &operator=(const RgbColorProfile &) = delete;

    RgbColorProfile(RgbColorProfile &&) noexcept;
    RgbColorProfile &operator=(RgbColorProfile &&) noexcept;
    ~RgbColorProfile();

    /// <summary>
    /// Validates an embedded RGB ICC profile. Empty, malformed, non-RGB, and
    /// non-image/device color-space profiles are rejected explicitly.
    /// </summary>
    [[nodiscard]] static ImageResult<RgbColorProfile>
    from_icc_bytes(const std::vector<std::byte> &icc_data);

    /// <summary>
    /// Returns the canonical sRGB profile used when an input has no color
    /// declaration. The returned bytes are suitable for container embedding.
    /// </summary>
    [[nodiscard]] static ImageResult<RgbColorProfile> create_srgb();

    /// <summary>
    /// Creates a serializable RGB ICC profile from complete chromaticities and
    /// a gamma transfer curve. This is used for PNG files that declare gAMA
    /// and cHRM but do not embed iCCP.
    /// </summary>
    [[nodiscard]] static ImageResult<RgbColorProfile>
    from_rgb_color_space(const RgbColorSpaceDefinition &definition);

    [[nodiscard]] const std::vector<std::byte> &icc_data() const noexcept;
    [[nodiscard]] const std::string            &description() const noexcept;

private:
    class Handle;

    RgbColorProfile(std::vector<std::byte>  icc_data,
                    std::string             description,
                    std::unique_ptr<Handle> handle) noexcept;

    [[nodiscard]] void *native_handle() const noexcept;

    std::vector<std::byte>  _icc_data;
    std::string             _description;
    std::unique_ptr<Handle> _handle;

    friend class ColorTransform;
    friend class ColorManagedCompositor;
};

/// <summary>
/// Resolves an image profile for rendering. A missing embedded profile is
/// explicitly assigned canonical sRGB; a present but invalid profile fails.
/// </summary>
[[nodiscard]] ImageResult<RgbColorProfile> resolve_image_color_profile(const DecodedImage &image);

/// <summary>
/// Re-encodes RGB/RGBA 8/16-bit samples from a source RGB profile into a
/// target RGB profile. Alpha remains straight and is copied unchanged. Pixel
/// rows may have independent padded strides.
/// </summary>
class ColorTransform final {
public:
    ColorTransform(const ColorTransform &)            = delete;
    ColorTransform &operator=(const ColorTransform &) = delete;

    ColorTransform(ColorTransform &&) noexcept;
    ColorTransform &operator=(ColorTransform &&) noexcept;
    ~ColorTransform();

    [[nodiscard]] static ImageResult<ColorTransform>
    create(const RgbColorProfile &source,
           const RgbColorProfile &target,
           PixelFormat            format,
           ColorRenderingIntent   intent = ColorRenderingIntent::RelativeColorimetric);

    /// <summary>
    /// Converts all effective pixels from source to destination. Both buffers
    /// must use the format supplied to create() and have identical dimensions.
    /// Padding bytes are not read or written.
    /// </summary>
    [[nodiscard]] ImageResult<void> apply(const PixelBuffer &source,
                                          PixelBuffer       &destination) const;

private:
    class Handle;

    ColorTransform(PixelFormat format, std::unique_ptr<Handle> handle) noexcept;

    PixelFormat             _format;
    std::unique_ptr<Handle> _handle;
};

} // namespace watermark::core
