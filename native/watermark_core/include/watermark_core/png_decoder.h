#pragma once

#include "watermark_core/image_codec.h"

namespace watermark::core {

/// <summary>
/// Decodes PNG files into the codec-neutral DecodedImage model, normalizing
/// samples to RGB/RGBA 8/16-bit layouts and resolves valid iCCP, sRGB, or
/// complete gAMA/cHRM color declarations to owned ICC bytes.
/// </summary>
class PngDecoder final : public ImageDecoder {
public:
    [[nodiscard]] ImageFormat format() const noexcept override;

    [[nodiscard]] ImageResult<DecodedImage> decode(const std::filesystem::path &path,
                                                   const DecodeOptions         &options) override;
};

} // namespace watermark::core
