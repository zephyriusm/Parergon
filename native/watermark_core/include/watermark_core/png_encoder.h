#pragma once

#include <cstdint>
#include <optional>
#include <utility>

#include "watermark_core/decoded_image.h"
#include "watermark_core/encoded_image.h"
#include "watermark_core/image_error.h"

namespace watermark::core {

/// <summary>
/// Controls whether PNG encoding keeps the source samples or quantizes
/// 16-bit samples for a smaller delivery image.
/// </summary>
enum class PngOutputBitDepth {
    PreserveSource,
    Eight,
};

/// <summary>
/// Selects the libpng row filter set used before DEFLATE compression. Default
/// deliberately preserves libpng's existing adaptive behaviour.
/// </summary>
enum class PngFilterStrategy {
    Default,
    None,
    Sub,
    Up,
    Average,
    Paeth,
};

/// <summary>
/// PNG parameters supported by the Phase 8.5 encoder. Compression level changes
/// speed and output size, never decoded pixel values. Eight-bit output is
/// intentionally opt-in here so intermediate lossless encodes retain samples;
/// final export selects it explicitly.
/// </summary>
struct PngEncodeOptions {
    int               compression_level    = 6;
    PngOutputBitDepth output_bit_depth     = PngOutputBitDepth::PreserveSource;
    bool              dither_16bit_to_8bit = false;
    PngFilterStrategy filter_strategy      = PngFilterStrategy::Default;
};

/// <summary>
/// Optional timings from a single PNG encode operation. Values include only
/// native work inside PngEncoder, not the caller's file write.
/// </summary>
struct PngEncodeTiming {
    std::uint64_t quantization_microseconds = 0;
    std::uint64_t encoding_microseconds     = 0;
};

/// <summary>
/// Holds either a borrowed source image or a single owned 8-bit quantization
/// result. It lets a caller prepare delivery pixels once, then encode the exact
/// same pixels with more than one compression configuration. When it borrows
/// source pixels, that source image must outlive this object.
/// </summary>
class PngPreparedImage final {
public:
    [[nodiscard]] const DecodedImage &image() const noexcept
    {
        return prepared_image_.has_value() ? *prepared_image_ : *source_image_;
    }

    [[nodiscard]] bool was_quantized() const noexcept
    {
        return prepared_image_.has_value();
    }

private:
    friend class PngEncoder;

    explicit PngPreparedImage(const DecodedImage &source_image) noexcept
        : source_image_(&source_image)
    {}

    explicit PngPreparedImage(DecodedImage &&prepared_image)
        : prepared_image_(std::move(prepared_image))
    {}

    const DecodedImage         *source_image_ = nullptr;
    std::optional<DecodedImage> prepared_image_;
};

/// <summary>
/// Encodes RGB/RGBA 8/16-bit pixels into an in-memory PNG container using
/// libpng. Alpha remains straight and unmodified. It writes the image's
/// validated RGB ICC profile, or canonical sRGB when none is declared.
/// </summary>
class PngEncoder final {
public:
    [[nodiscard]] ImageFormat format() const noexcept;

    /// <summary>
    /// Validates image storage and performs requested 16-bit-to-8-bit
    /// quantization at most once. Eight-bit images are borrowed without a copy.
    /// </summary>
    [[nodiscard]] ImageResult<PngPreparedImage>
    prepare_for_encoding(const DecodedImage &image,
                         PngOutputBitDepth   output_bit_depth,
                         bool                dither_16bit_to_8bit,
                         PngEncodeTiming    *timing = nullptr) const;

    /// <summary>
    /// Encodes already prepared pixels. It never quantizes or otherwise changes
    /// samples, so only compression level and filter can affect the container.
    /// </summary>
    [[nodiscard]] ImageResult<EncodedImage>
    encode_prepared(const PngPreparedImage &prepared_image,
                    int                     compression_level,
                    PngFilterStrategy       filter_strategy,
                    PngEncodeTiming        *timing = nullptr) const;

    [[nodiscard]] ImageResult<EncodedImage> encode(const DecodedImage     &image,
                                                   const PngEncodeOptions &options,
                                                   PngEncodeTiming        *timing = nullptr) const;
};

} // namespace watermark::core
