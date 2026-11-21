#include "watermark_core/decoded_image.h"

#include <stdexcept>
#include <utility>

namespace watermark::core {

DecodedImage::DecodedImage(PixelBuffer                 pixels,
                           ImageFormat                 source_format,
                           std::optional<ColorProfile> color_profile,
                           MetadataBundle              metadata)
    : _pixels(std::move(pixels)),
      _source_format(source_format),
      _color_profile(std::move(color_profile)),
      _metadata(std::move(metadata))
{
    if (_pixels.is_empty()) {
        throw std::invalid_argument("A decoded image requires a non-empty pixel buffer.");
    }

    if (!is_supported_image_format(source_format)) {
        throw std::invalid_argument("Decoded image source format is not supported.");
    }
}

PixelBuffer &DecodedImage::pixels() noexcept
{
    return _pixels;
}

const PixelBuffer &DecodedImage::pixels() const noexcept
{
    return _pixels;
}

ImageFormat DecodedImage::source_format() const noexcept
{
    return _source_format;
}

const std::optional<ColorProfile> &DecodedImage::color_profile() const noexcept
{
    return _color_profile;
}

const MetadataBundle &DecodedImage::metadata() const noexcept
{
    return _metadata;
}

} // namespace watermark::core
