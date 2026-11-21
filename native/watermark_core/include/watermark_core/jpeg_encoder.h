#pragma once

#include "watermark_core/decoded_image.h"
#include "watermark_core/encoded_image.h"
#include "watermark_core/image_error.h"

namespace watermark::core {

/// <summary>
/// JPEG parameters supported by the Phase 8.5 encoder.
/// A quality of zero is accepted for compatibility with the existing native
/// render contract; libjpeg-turbo defines its resulting quantization behavior.
/// </summary>
struct JpegEncodeOptions {
    int quality = 95;
};

/// <summary>
/// Encodes RGB8 pixels into an in-memory JPEG container using libjpeg-turbo.
/// It writes the image's validated RGB ICC profile, or canonical sRGB when
/// the image has no declaration. It does not write files, transform alpha, or
/// preserve unrelated metadata.
/// </summary>
class JpegEncoder final {
public:
    [[nodiscard]] ImageFormat format() const noexcept;

    [[nodiscard]] ImageResult<EncodedImage> encode(const DecodedImage      &image,
                                                   const JpegEncodeOptions &options) const;
};

} // namespace watermark::core
