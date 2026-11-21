#pragma once

#include <cstddef>
#include <filesystem>
#include <optional>

#include "watermark_core/decoded_image.h"
#include "watermark_core/image_error.h"

namespace watermark::core {

/// <summary>
/// Codec-independent decode behavior. JPEG may use target_long_edge to select
/// a libjpeg-turbo scaled decode before a caller performs a final resample.
/// PNG intentionally decodes at its controlled original resolution.
/// </summary>
struct DecodeOptions {
    std::optional<std::size_t> target_long_edge;
};

/// <summary>
/// Reads one encoded image format into the native decoded-image model.
/// </summary>
class ImageDecoder {
public:
    virtual ~ImageDecoder() = default;

    [[nodiscard]] virtual ImageFormat format() const noexcept = 0;

    [[nodiscard]] virtual ImageResult<DecodedImage> decode(const std::filesystem::path &path,
                                                           const DecodeOptions &options) = 0;
};

} // namespace watermark::core
