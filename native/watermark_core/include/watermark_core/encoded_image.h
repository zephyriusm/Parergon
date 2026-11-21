#pragma once

#include <cstddef>
#include <vector>

#include "watermark_core/image_format.h"

namespace watermark::core {

/// <summary>
/// An encoded image container held entirely in memory.
/// Ancillary metadata, color profiles, file names, and output paths intentionally
/// remain outside this pixel-encoding result.
/// </summary>
struct EncodedImage {
    ImageFormat            format;
    std::vector<std::byte> data;
};

} // namespace watermark::core
