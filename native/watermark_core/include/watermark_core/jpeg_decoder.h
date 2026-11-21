#pragma once

#include <span>

#include "watermark_core/image_codec.h"

namespace watermark::core {

/// <summary>
/// Phase 8.3 JPEG decoder backed by libjpeg-turbo's libjpeg API.
/// It produces tightly packed Rgb8 pixels and preserves validated embedded RGB
/// ICC bytes.
/// </summary>
class JpegDecoder final : public ImageDecoder {
public:
    [[nodiscard]] ImageFormat format() const noexcept override;

    [[nodiscard]] ImageResult<DecodedImage> decode(const std::filesystem::path &path,
                                                   const DecodeOptions         &options) override;

    /// <summary>
    /// Decodes one complete JPEG byte sequence. Thumbnail extraction uses this
    /// for a validated EXIF IFD1 JPEG without materializing a temporary file.
    /// </summary>
    [[nodiscard]] ImageResult<DecodedImage> decode_bytes(std::span<const std::byte> encoded_bytes,
                                                         const DecodeOptions       &options);
};

} // namespace watermark::core
