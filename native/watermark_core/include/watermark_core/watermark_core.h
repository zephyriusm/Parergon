#pragma once

#include "watermark_core/color_compositor.h"
#include "watermark_core/color_management.h"
#include "watermark_core/decoded_image.h"
#include "watermark_core/encoded_image.h"
#include "watermark_core/image_codec.h"
#include "watermark_core/info_bar_text_renderer.h"
#include "watermark_core/jpeg_decoder.h"
#include "watermark_core/jpeg_encoder.h"
#include "watermark_core/layout_error.h"
#include "watermark_core/layout_types.h"
#include "watermark_core/native_render_request.h"
#include "watermark_core/pixel_buffer.h"
#include "watermark_core/pixel_format.h"
#include "watermark_core/png_decoder.h"
#include "watermark_core/png_encoder.h"
#include "watermark_core/render_contract.h"
#include "watermark_core/raster_frame_renderer.h"
#include "watermark_core/text_measurement_api.h"

namespace watermark::core {

struct Version {
    int major;
    int minor;
    int patch;
};

[[nodiscard]] Version get_version() noexcept;

}  // namespace watermark::core
