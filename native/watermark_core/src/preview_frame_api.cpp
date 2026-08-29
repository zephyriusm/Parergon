#include "watermark_renderer/preview_frame_api.h"
#include "watermark_renderer/export_file_api.h"

#include <algorithm>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <limits>
#include <memory>
#include <new>
#include <optional>
#include <cmath>
#include <string>
#include <stdexcept>
#include <string_view>
#include <utility>
#include <vector>

#if defined(_WIN32)
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#else
#include <cerrno>
#include <fcntl.h>
#include <unistd.h>
#endif

#include "watermark_core/color_management.h"
#include "watermark_core/decoded_image.h"
#include "watermark_core/jpeg_decoder.h"
#include "watermark_core/jpeg_encoder.h"
#include "watermark_core/native_render_request.h"
#include "watermark_core/png_decoder.h"
#include "watermark_core/png_encoder.h"
#include "watermark_core/raster_frame_renderer.h"
#include "watermark_core/render_contract.h"

namespace {

class PreviewFrameOwner final {
public:
    explicit PreviewFrameOwner(std::size_t data_size)
        : pixels_(data_size) {
    }

    explicit PreviewFrameOwner(std::vector<std::uint8_t> pixels) noexcept
        : pixels_(std::move(pixels)) {
    }

    [[nodiscard]] const std::uint8_t* data() const noexcept {
        return pixels_.data();
    }

    void fill_test_pattern(
        std::uint32_t width,
        std::uint32_t height,
        std::uint64_t row_stride) noexcept {
        for (std::uint32_t y = 0; y < height; ++y) {
            auto* row = pixels_.data() + (static_cast<std::size_t>(y) * static_cast<std::size_t>(row_stride));
            for (std::uint32_t x = 0; x < width; ++x) {
                const auto alpha = static_cast<std::uint8_t>((x + y) % 2 == 0 ? 0xff : 0x80);
                const auto pixel_offset = static_cast<std::size_t>(x) * 4U;

                // BGRA8 values are intentionally no larger than alpha so the
                // diagnostic pattern remains valid premultiplied-alpha data.
                row[pixel_offset] = alpha;
                row[pixel_offset + 1U] = static_cast<std::uint8_t>(alpha / 2U);
                row[pixel_offset + 2U] = 0U;
                row[pixel_offset + 3U] = alpha;
            }
        }
    }

private:
    std::vector<std::uint8_t> pixels_;
};

class PreviewProxyOwner final {
public:
    PreviewProxyOwner(
        watermark::core::DecodedImage source,
        watermark::core::ImageFormat source_image_format,
        std::uint32_t color_configuration) noexcept
        : source_(std::move(source))
        , source_image_format_(source_image_format)
        , color_configuration_(color_configuration) {
    }

    [[nodiscard]] const watermark::core::DecodedImage& source() const noexcept {
        return source_;
    }

    [[nodiscard]] watermark::core::ImageFormat source_image_format() const noexcept {
        return source_image_format_;
    }

    [[nodiscard]] std::uint32_t color_configuration() const noexcept {
        return color_configuration_;
    }

private:
    watermark::core::DecodedImage source_;
    watermark::core::ImageFormat source_image_format_;
    std::uint32_t color_configuration_;
};

[[nodiscard]] bool try_multiply(
    std::uint64_t left,
    std::uint64_t right,
    std::uint64_t* output) noexcept {
    if (left != 0 && right > std::numeric_limits<std::uint64_t>::max() / left) {
        return false;
    }

    *output = left * right;
    return true;
}

[[nodiscard]] bool try_add(
    std::uint64_t left,
    std::uint64_t right,
    std::uint64_t* output) noexcept {
    if (right > std::numeric_limits<std::uint64_t>::max() - left) {
        return false;
    }

    *output = left + right;
    return true;
}

[[nodiscard]] bool fits_size_t(std::uint64_t value) noexcept {
    return value <= static_cast<std::uint64_t>(std::numeric_limits<std::size_t>::max());
}

struct PreparedPixelInput {
    watermark::core::PixelFormat pixel_format;
    watermark::core::ImageFormat source_image_format;
    std::size_t width;
    std::size_t height;
    std::size_t row_stride;
    std::size_t icc_profile_size;
    std::size_t composition_json_size;
};

struct PreviewFileInput {
    watermark::core::ImageFormat source_image_format;
    std::size_t source_path_size;
    std::size_t composition_json_size;
};

struct PreviewProxyInput {
    watermark::core::ImageFormat source_image_format;
    std::uint32_t orientation;
    std::uint32_t color_configuration;
    std::uint32_t target_long_edge;
    std::size_t source_path_size;
};

struct PreviewProxyRenderInput {
    PreviewProxyOwner* proxy_owner;
    std::size_t composition_json_size;
};

[[nodiscard]] std::optional<watermark::core::PixelFormat> to_core_pixel_format(
    std::uint32_t pixel_format) noexcept {
    using watermark::core::PixelFormat;

    switch (pixel_format) {
    case PREVIEW_INPUT_PIXEL_FORMAT_RGB8:
        return PixelFormat::Rgb8;
    case PREVIEW_INPUT_PIXEL_FORMAT_RGBA8:
        return PixelFormat::Rgba8;
    case PREVIEW_INPUT_PIXEL_FORMAT_RGB16:
        return PixelFormat::Rgb16;
    case PREVIEW_INPUT_PIXEL_FORMAT_RGBA16:
        return PixelFormat::Rgba16;
    default:
        return std::nullopt;
    }
}

[[nodiscard]] std::optional<watermark::core::ImageFormat> to_core_image_format(
    std::uint32_t source_image_format) noexcept {
    using watermark::core::ImageFormat;

    switch (source_image_format) {
    case PREVIEW_SOURCE_IMAGE_FORMAT_JPEG:
        return ImageFormat::Jpeg;
    case PREVIEW_SOURCE_IMAGE_FORMAT_PNG:
        return ImageFormat::Png;
    default:
        return std::nullopt;
    }
}

[[nodiscard]] bool is_valid_orientation(std::uint32_t orientation) noexcept {
    return orientation >= PREVIEW_IMAGE_ORIENTATION_NORMAL
        && orientation <= PREVIEW_IMAGE_ORIENTATION_ROTATE_90_COUNTERCLOCKWISE;
}

[[nodiscard]] bool is_valid_color_configuration(std::uint32_t color_configuration) noexcept {
    return color_configuration == PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB;
}

[[nodiscard]] PreviewFrameStatus validate_render_request(
    const NativePreviewRenderRequest& request,
    PreparedPixelInput* prepared_input) noexcept {
    if (prepared_input == nullptr
        || request.width == 0
        || request.height == 0
        || request.width > static_cast<std::uint32_t>(std::numeric_limits<std::int32_t>::max())
        || request.height > static_cast<std::uint32_t>(std::numeric_limits<std::int32_t>::max())
        || request.data == nullptr
        || request.composition_json_utf8 == nullptr
        || request.composition_json_size == 0) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    const auto pixel_format = to_core_pixel_format(request.pixel_format);
    const auto source_image_format = to_core_image_format(request.source_image_format);
    if (!pixel_format.has_value() || !source_image_format.has_value()) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    const auto format_info = watermark::core::get_pixel_format_info(*pixel_format);
    std::uint64_t minimum_row_stride = 0;
    std::uint64_t minimum_data_size = 0;
    if (format_info.bytes_per_pixel == 0
        || !try_multiply(request.width, format_info.bytes_per_pixel, &minimum_row_stride)
        || request.row_stride < minimum_row_stride
        || !try_multiply(request.row_stride, request.height, &minimum_data_size)
        || request.data_size < minimum_data_size
        || (request.icc_profile_size != 0 && request.icc_profile_data == nullptr)
        || !fits_size_t(request.row_stride)
        || !fits_size_t(minimum_data_size)
        || !fits_size_t(request.icc_profile_size)
        || !fits_size_t(request.composition_json_size)) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    *prepared_input = PreparedPixelInput {
        .pixel_format = *pixel_format,
        .source_image_format = *source_image_format,
        .width = static_cast<std::size_t>(request.width),
        .height = static_cast<std::size_t>(request.height),
        .row_stride = static_cast<std::size_t>(request.row_stride),
        .icc_profile_size = static_cast<std::size_t>(request.icc_profile_size),
        .composition_json_size = static_cast<std::size_t>(request.composition_json_size),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

[[nodiscard]] PreviewFrameStatus validate_file_render_request(
    const NativePreviewFileRenderRequest& request,
    PreviewFileInput* file_input) noexcept {
    if (file_input == nullptr
        || request.source_path_utf8 == nullptr
        || request.source_path_size == 0
        || request.composition_json_utf8 == nullptr
        || request.composition_json_size == 0
        || !fits_size_t(request.source_path_size)
        || !fits_size_t(request.composition_json_size)) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    const auto source_image_format = to_core_image_format(request.source_image_format);
    if (!source_image_format.has_value()) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    *file_input = PreviewFileInput {
        .source_image_format = *source_image_format,
        .source_path_size = static_cast<std::size_t>(request.source_path_size),
        .composition_json_size = static_cast<std::size_t>(request.composition_json_size),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

[[nodiscard]] PreviewFrameStatus validate_proxy_request(
    const NativePreviewProxyRequest& request,
    PreviewProxyInput* proxy_input) noexcept {
    if (proxy_input == nullptr
        || request.source_path_utf8 == nullptr
        || request.source_path_size == 0
        || !fits_size_t(request.source_path_size)
        || !is_valid_orientation(request.orientation)
        || !is_valid_color_configuration(request.color_configuration)) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    const auto source_image_format = to_core_image_format(request.source_image_format);
    if (!source_image_format.has_value()) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    *proxy_input = PreviewProxyInput {
        .source_image_format = *source_image_format,
        .orientation = request.orientation,
        .color_configuration = request.color_configuration,
        .target_long_edge = request.target_long_edge,
        .source_path_size = static_cast<std::size_t>(request.source_path_size),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

[[nodiscard]] PreviewFrameStatus validate_proxy_render_request(
    const NativePreviewProxyRenderRequest& request,
    PreviewProxyRenderInput* proxy_input) noexcept {
    if (proxy_input == nullptr
        || request.proxy_handle == nullptr
        || request.composition_json_utf8 == nullptr
        || request.composition_json_size == 0
        || !fits_size_t(request.composition_json_size)) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    *proxy_input = PreviewProxyRenderInput {
        .proxy_owner = static_cast<PreviewProxyOwner*>(request.proxy_handle),
        .composition_json_size = static_cast<std::size_t>(request.composition_json_size),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

[[nodiscard]] watermark::core::DecodedImage copy_prepared_source(
    const NativePreviewRenderRequest& request,
    const PreparedPixelInput& input) {
    auto pixels = watermark::core::PixelBuffer(
        input.width,
        input.height,
        input.pixel_format);
    const auto tight_row_stride = pixels.tight_row_stride();
    for (std::size_t y = 0; y < input.height; ++y) {
        const auto source_offset = y * input.row_stride;
        const auto destination = pixels.row(y);
        std::memcpy(
            destination.data(),
            request.data + source_offset,
            tight_row_stride);
    }

    std::optional<watermark::core::ColorProfile> color_profile;
    if (input.icc_profile_size != 0) {
        watermark::core::ColorProfile profile;
        profile.icc_data.resize(input.icc_profile_size);
        std::memcpy(
            profile.icc_data.data(),
            request.icc_profile_data,
            input.icc_profile_size);
        color_profile = std::move(profile);
    }

    return watermark::core::DecodedImage(
        std::move(pixels),
        input.source_image_format,
        std::move(color_profile));
}

[[nodiscard]] watermark::core::ImageResult<watermark::core::DecodedImage> decode_source_file(
    watermark::core::ImageFormat source_image_format,
    std::size_t source_path_size,
    const std::uint8_t* source_path_bytes,
    std::uint32_t target_long_edge = 0U) {
    if (source_path_bytes == nullptr || source_path_size == 0) {
        throw std::invalid_argument("Preview source path is required.");
    }

    const auto source_path_utf8 = std::u8string(
        reinterpret_cast<const char8_t*>(source_path_bytes),
        source_path_size);
    const auto source_path = std::filesystem::path(source_path_utf8);
    watermark::core::DecodeOptions options;
    if (target_long_edge != 0U) {
        options.target_long_edge = target_long_edge;
    }

    switch (source_image_format) {
    case watermark::core::ImageFormat::Jpeg: {
        watermark::core::JpegDecoder decoder;
        return decoder.decode(source_path, options);
    }
    case watermark::core::ImageFormat::Png: {
        watermark::core::PngDecoder decoder;
        return decoder.decode(source_path, options);
    }
    default:
        throw std::invalid_argument("Preview rendering does not support this source image format.");
    }
}

[[nodiscard]] std::optional<watermark::core::ColorProfile> copy_color_profile(
    const watermark::core::DecodedImage& source) {
    if (!source.color_profile().has_value()) {
        return std::nullopt;
    }

    return watermark::core::ColorProfile {
        .icc_data = source.color_profile()->icc_data,
    };
}

[[nodiscard]] std::uint16_t read_channel(
    const watermark::core::PixelBuffer& pixels,
    std::size_t x,
    std::size_t y,
    std::size_t channel) {
    const auto format = pixels.format_info();
    const auto bytes_per_channel = static_cast<std::size_t>(format.bits_per_channel / 8U);
    const auto offset = x * static_cast<std::size_t>(format.bytes_per_pixel)
        + channel * bytes_per_channel;
    const auto row = pixels.row(y);
    if (format.bits_per_channel == 8) {
        return std::to_integer<std::uint8_t>(row[offset]);
    }

    std::uint16_t sample = 0;
    std::memcpy(&sample, row.data() + offset, sizeof(sample));
    return sample;
}

void write_channel(
    watermark::core::PixelBuffer& pixels,
    std::size_t x,
    std::size_t y,
    std::size_t channel,
    std::uint16_t sample) {
    const auto format = pixels.format_info();
    const auto bytes_per_channel = static_cast<std::size_t>(format.bits_per_channel / 8U);
    const auto offset = x * static_cast<std::size_t>(format.bytes_per_pixel)
        + channel * bytes_per_channel;
    auto row = pixels.row(y);
    if (format.bits_per_channel == 8) {
        row[offset] = std::byte { static_cast<unsigned char>(sample) };
        return;
    }

    std::memcpy(row.data() + offset, &sample, sizeof(sample));
}

[[nodiscard]] watermark::core::DecodedImage orient_source(
    watermark::core::DecodedImage source,
    std::uint32_t orientation) {
    if (orientation == PREVIEW_IMAGE_ORIENTATION_NORMAL) {
        return std::move(source);
    }

    const auto& source_pixels = source.pixels();
    const auto format = source_pixels.format_info();
    if (source_pixels.is_empty()
        || source_pixels.width() == 0
        || source_pixels.height() == 0
        || format.bytes_per_pixel == 0) {
        throw std::invalid_argument("Preview proxy source pixels are invalid.");
    }

    const auto swaps_axes = orientation >= PREVIEW_IMAGE_ORIENTATION_TRANSPOSE;
    const auto target_width = swaps_axes ? source_pixels.height() : source_pixels.width();
    const auto target_height = swaps_axes ? source_pixels.width() : source_pixels.height();
    watermark::core::PixelBuffer target(target_width, target_height, source_pixels.format());
    const auto bytes_per_pixel = static_cast<std::size_t>(format.bytes_per_pixel);

    for (std::size_t y = 0; y < target_height; ++y) {
        for (std::size_t x = 0; x < target_width; ++x) {
            std::size_t source_x = 0;
            std::size_t source_y = 0;
            switch (orientation) {
            case PREVIEW_IMAGE_ORIENTATION_FLIP_HORIZONTAL:
                source_x = source_pixels.width() - 1U - x;
                source_y = y;
                break;
            case PREVIEW_IMAGE_ORIENTATION_ROTATE_180:
                source_x = source_pixels.width() - 1U - x;
                source_y = source_pixels.height() - 1U - y;
                break;
            case PREVIEW_IMAGE_ORIENTATION_FLIP_VERTICAL:
                source_x = x;
                source_y = source_pixels.height() - 1U - y;
                break;
            case PREVIEW_IMAGE_ORIENTATION_TRANSPOSE:
                source_x = y;
                source_y = x;
                break;
            case PREVIEW_IMAGE_ORIENTATION_ROTATE_90_CLOCKWISE:
                source_x = y;
                source_y = source_pixels.height() - 1U - x;
                break;
            case PREVIEW_IMAGE_ORIENTATION_TRANSVERSE:
                source_x = source_pixels.width() - 1U - y;
                source_y = source_pixels.height() - 1U - x;
                break;
            case PREVIEW_IMAGE_ORIENTATION_ROTATE_90_COUNTERCLOCKWISE:
                source_x = source_pixels.width() - 1U - y;
                source_y = x;
                break;
            default:
                throw std::invalid_argument("Preview image orientation is invalid.");
            }

            const auto source_row = source_pixels.row(source_y);
            auto target_row = target.row(y);
            std::memcpy(
                target_row.data() + (x * bytes_per_pixel),
                source_row.data() + (source_x * bytes_per_pixel),
                bytes_per_pixel);
        }
    }

    return watermark::core::DecodedImage(
        std::move(target),
        source.source_format(),
        copy_color_profile(source));
}

[[nodiscard]] std::pair<std::size_t, std::size_t> resolve_proxy_size(
    const watermark::core::PixelBuffer& source,
    std::uint32_t target_long_edge) {
    if (source.width() == 0 || source.height() == 0) {
        throw std::invalid_argument("Preview proxy source dimensions are invalid.");
    }

    const auto source_long_edge = std::max(source.width(), source.height());
    if (target_long_edge == 0U || target_long_edge >= source_long_edge) {
        return { source.width(), source.height() };
    }

    std::uint64_t width_product = 0;
    std::uint64_t height_product = 0;
    if (!try_multiply(source.width(), target_long_edge, &width_product)
        || !try_multiply(source.height(), target_long_edge, &height_product)
        || width_product > std::numeric_limits<std::size_t>::max() - (source_long_edge / 2U)
        || height_product > std::numeric_limits<std::size_t>::max() - (source_long_edge / 2U)) {
        throw std::overflow_error("Preview proxy dimensions overflow the native address space.");
    }

    const auto target_width = std::max<std::size_t>(
        1U,
        static_cast<std::size_t>((width_product + (source_long_edge / 2U)) / source_long_edge));
    const auto target_height = std::max<std::size_t>(
        1U,
        static_cast<std::size_t>((height_product + (source_long_edge / 2U)) / source_long_edge));
    return { target_width, target_height };
}

[[nodiscard]] watermark::core::DecodedImage resize_source(
    const watermark::core::DecodedImage& source,
    std::size_t target_width,
    std::size_t target_height) {
    const auto& source_pixels = source.pixels();
    const auto format = source_pixels.format_info();
    if (target_width == source_pixels.width() && target_height == source_pixels.height()) {
        throw std::invalid_argument("Preview proxy resize must only be called for changed dimensions.");
    }

    if (source_pixels.is_empty()
        || source_pixels.width() == 0
        || source_pixels.height() == 0
        || (format.channel_count != 3 && format.channel_count != 4)
        || (format.bits_per_channel != 8 && format.bits_per_channel != 16)
        || format.bytes_per_pixel == 0) {
        throw std::invalid_argument("Preview proxy resize requires RGB/RGBA 8/16-bit pixels.");
    }

    watermark::core::PixelBuffer target(target_width, target_height, source_pixels.format());
    const auto max_sample = format.bits_per_channel == 8 ? 255.0 : 65535.0;
    for (std::size_t y = 0; y < target_height; ++y) {
        const auto source_y = ((static_cast<double>(y) + 0.5)
            * static_cast<double>(source_pixels.height()) / static_cast<double>(target_height)) - 0.5;
        const auto y0_unclamped = static_cast<std::int64_t>(std::floor(source_y));
        const auto y0 = static_cast<std::size_t>(std::clamp<std::int64_t>(
            y0_unclamped,
            0,
            static_cast<std::int64_t>(source_pixels.height() - 1U)));
        const auto y1 = std::min(y0 + 1U, source_pixels.height() - 1U);
        const auto y_weight = source_y - static_cast<double>(y0_unclamped);
        for (std::size_t x = 0; x < target_width; ++x) {
            const auto source_x = ((static_cast<double>(x) + 0.5)
                * static_cast<double>(source_pixels.width()) / static_cast<double>(target_width)) - 0.5;
            const auto x0_unclamped = static_cast<std::int64_t>(std::floor(source_x));
            const auto x0 = static_cast<std::size_t>(std::clamp<std::int64_t>(
                x0_unclamped,
                0,
                static_cast<std::int64_t>(source_pixels.width() - 1U)));
            const auto x1 = std::min(x0 + 1U, source_pixels.width() - 1U);
            const auto x_weight = source_x - static_cast<double>(x0_unclamped);
            const auto sample = [&](std::size_t channel) {
                const auto top = static_cast<double>(read_channel(source_pixels, x0, y0, channel))
                    + (static_cast<double>(read_channel(source_pixels, x1, y0, channel))
                        - static_cast<double>(read_channel(source_pixels, x0, y0, channel))) * x_weight;
                const auto bottom = static_cast<double>(read_channel(source_pixels, x0, y1, channel))
                    + (static_cast<double>(read_channel(source_pixels, x1, y1, channel))
                        - static_cast<double>(read_channel(source_pixels, x0, y1, channel))) * x_weight;
                return top + ((bottom - top) * y_weight);
            };

            if (format.has_alpha) {
                const auto alpha = std::clamp(sample(3U), 0.0, max_sample);
                for (std::size_t channel = 0; channel < 3U; ++channel) {
                    const auto premultiplied = [&](std::size_t sample_x, std::size_t sample_y) {
                        return static_cast<double>(read_channel(source_pixels, sample_x, sample_y, channel))
                            * static_cast<double>(read_channel(source_pixels, sample_x, sample_y, 3U))
                            / max_sample;
                    };
                    const auto top = premultiplied(x0, y0)
                        + (premultiplied(x1, y0) - premultiplied(x0, y0)) * x_weight;
                    const auto bottom = premultiplied(x0, y1)
                        + (premultiplied(x1, y1) - premultiplied(x0, y1)) * x_weight;
                    const auto color = alpha > 0.0
                        ? std::clamp((top + ((bottom - top) * y_weight)) * max_sample / alpha, 0.0, max_sample)
                        : 0.0;
                    write_channel(target, x, y, channel, static_cast<std::uint16_t>(std::lround(color)));
                }
                write_channel(target, x, y, 3U, static_cast<std::uint16_t>(std::lround(alpha)));
            } else {
                for (std::size_t channel = 0; channel < 3U; ++channel) {
                    write_channel(
                        target,
                        x,
                        y,
                        channel,
                        static_cast<std::uint16_t>(std::lround(std::clamp(sample(channel), 0.0, max_sample))));
                }
            }
        }
    }

    return watermark::core::DecodedImage(
        std::move(target),
        source.source_format(),
        copy_color_profile(source));
}

[[nodiscard]] watermark::core::DecodedImage prepare_proxy_source(
    watermark::core::DecodedImage decoded,
    std::uint32_t orientation,
    std::uint32_t target_long_edge) {
    auto oriented = orient_source(std::move(decoded), orientation);
    const auto [target_width, target_height] = resolve_proxy_size(oriented.pixels(), target_long_edge);
    if (target_width == oriented.pixels().width() && target_height == oriented.pixels().height()) {
        return std::move(oriented);
    }

    return resize_source(oriented, target_width, target_height);
}

[[nodiscard]] std::uint16_t load_u16(const std::byte* source) noexcept {
    std::uint16_t value = 0;
    std::memcpy(&value, source, sizeof(value));
    return value;
}

[[nodiscard]] std::uint8_t reduce_to_u8(std::uint16_t value) noexcept {
    return static_cast<std::uint8_t>((static_cast<std::uint32_t>(value) + 128U) / 257U);
}

[[nodiscard]] std::uint8_t premultiply(
    std::uint8_t component,
    std::uint8_t alpha) noexcept {
    return static_cast<std::uint8_t>(
        (static_cast<std::uint32_t>(component) * alpha + 127U) / 255U);
}

[[nodiscard]] bool convert_to_srgb_bgra_premultiplied(
    const watermark::core::DecodedImage& rendered,
    std::vector<std::uint8_t>* output_pixels) {
    if (output_pixels == nullptr) {
        return false;
    }

    const auto& rendered_pixels = rendered.pixels();
    const auto format = rendered_pixels.format();
    const auto format_info = rendered_pixels.format_info();
    if (rendered_pixels.width() == 0
        || rendered_pixels.height() == 0
        || format_info.bytes_per_pixel == 0) {
        return false;
    }

    const watermark::core::PixelBuffer* srgb_pixels = &rendered_pixels;
    std::optional<watermark::core::PixelBuffer> converted_pixels;
    if (rendered.color_profile().has_value()) {
        const auto source_profile = watermark::core::resolve_image_color_profile(rendered);
        const auto target_profile = watermark::core::RgbColorProfile::create_srgb();
        if (!source_profile.succeeded() || !target_profile.succeeded()) {
            return false;
        }

        const auto transform = watermark::core::ColorTransform::create(
            source_profile.value(),
            target_profile.value(),
            format);
        if (!transform.succeeded()) {
            return false;
        }

        converted_pixels.emplace(
            rendered_pixels.width(),
            rendered_pixels.height(),
            format);
        const auto conversion = transform.value().apply(rendered_pixels, *converted_pixels);
        if (!conversion.succeeded()) {
            return false;
        }

        srgb_pixels = &*converted_pixels;
    }
    // A rendered image without a declared profile is already defined by the
    // core contract as sRGB, so its identity conversion needs no extra raster.

    std::uint64_t row_stride = 0;
    std::uint64_t data_size = 0;
    if (!try_multiply(srgb_pixels->width(), 4U, &row_stride)
        || !try_multiply(row_stride, srgb_pixels->height(), &data_size)
        || !fits_size_t(data_size)) {
        return false;
    }

    std::vector<std::uint8_t> packed_pixels(static_cast<std::size_t>(data_size));
    for (std::size_t y = 0; y < srgb_pixels->height(); ++y) {
        const auto source_row = srgb_pixels->row(y);
        auto* destination = packed_pixels.data() + (y * static_cast<std::size_t>(row_stride));
        for (std::size_t x = 0; x < srgb_pixels->width(); ++x) {
            const auto source_offset = x * static_cast<std::size_t>(format_info.bytes_per_pixel);
            const auto* source = source_row.data() + source_offset;

            std::uint8_t red = 0;
            std::uint8_t green = 0;
            std::uint8_t blue = 0;
            std::uint8_t alpha = 255U;
            switch (format) {
            case watermark::core::PixelFormat::Rgb8:
                red = static_cast<std::uint8_t>(source[0]);
                green = static_cast<std::uint8_t>(source[1]);
                blue = static_cast<std::uint8_t>(source[2]);
                break;
            case watermark::core::PixelFormat::Rgba8:
                red = static_cast<std::uint8_t>(source[0]);
                green = static_cast<std::uint8_t>(source[1]);
                blue = static_cast<std::uint8_t>(source[2]);
                alpha = static_cast<std::uint8_t>(source[3]);
                break;
            case watermark::core::PixelFormat::Rgb16:
                red = reduce_to_u8(load_u16(source));
                green = reduce_to_u8(load_u16(source + 2U));
                blue = reduce_to_u8(load_u16(source + 4U));
                break;
            case watermark::core::PixelFormat::Rgba16:
                red = reduce_to_u8(load_u16(source));
                green = reduce_to_u8(load_u16(source + 2U));
                blue = reduce_to_u8(load_u16(source + 4U));
                alpha = reduce_to_u8(load_u16(source + 6U));
                break;
            default:
                return false;
            }

            const auto destination_offset = x * 4U;
            destination[destination_offset] = premultiply(blue, alpha);
            destination[destination_offset + 1U] = premultiply(green, alpha);
            destination[destination_offset + 2U] = premultiply(red, alpha);
            destination[destination_offset + 3U] = alpha;
        }
    }

    *output_pixels = std::move(packed_pixels);
    return true;
}

[[nodiscard]] PreviewFrameStatus validate(const NativePreviewFrame& frame) noexcept {
    if (frame.width == 0
        || frame.height == 0
        || frame.pixel_format != PREVIEW_PIXEL_FORMAT_BGRA8
        || frame.alpha_mode != PREVIEW_ALPHA_MODE_PREMULTIPLIED
        || frame.data == nullptr
        || frame.frame_handle == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    std::uint64_t minimum_row_stride = 0;
    std::uint64_t minimum_data_size = 0;
    if (!try_multiply(frame.width, 4U, &minimum_row_stride)
        || frame.row_stride < minimum_row_stride
        || !try_multiply(frame.row_stride, frame.height, &minimum_data_size)
        || frame.data_size < minimum_data_size) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    return PREVIEW_FRAME_STATUS_SUCCESS;
}

[[nodiscard]] PreviewFrameStatus render_decoded_source(
    const watermark::core::DecodedImage& source,
    const watermark::core::NativeCompositionPlan& composition,
    NativePreviewFrame* output) {
    const watermark::core::RasterFrameRenderer renderer;
    const auto rendered = renderer.render(source, composition);
    if (!rendered.succeeded()) {
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }

    const auto& rendered_image = rendered.value();
    const auto width = rendered_image.pixels().width();
    const auto height = rendered_image.pixels().height();
    if (width > std::numeric_limits<std::uint32_t>::max()
        || height > std::numeric_limits<std::uint32_t>::max()) {
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    }

    std::vector<std::uint8_t> output_pixels;
    if (!convert_to_srgb_bgra_premultiplied(rendered_image, &output_pixels)) {
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }

    auto owner = std::make_unique<PreviewFrameOwner>(std::move(output_pixels));
    const auto row_stride = static_cast<std::uint64_t>(width) * 4U;
    const NativePreviewFrame frame {
        .width = static_cast<std::uint32_t>(width),
        .height = static_cast<std::uint32_t>(height),
        .pixel_format = PREVIEW_PIXEL_FORMAT_BGRA8,
        .alpha_mode = PREVIEW_ALPHA_MODE_PREMULTIPLIED,
        .row_stride = row_stride,
        .data = owner->data(),
        .data_size = row_stride * height,
        .frame_handle = owner.get(),
    };
    if (validate(frame) != PREVIEW_FRAME_STATUS_SUCCESS) {
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }

    *output = frame;
    static_cast<void>(owner.release());
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

enum class ExclusiveWriteResult {
    Success,
    Exists,
    Failed,
};

[[nodiscard]] std::filesystem::path path_from_utf8(const std::string& value) {
    std::u8string utf8_path;
    utf8_path.reserve(value.size());
    for (const auto byte : value) {
        utf8_path.push_back(static_cast<char8_t>(static_cast<unsigned char>(byte)));
    }

    return std::filesystem::path(utf8_path);
}

[[nodiscard]] ExclusiveWriteResult write_new_binary_file(
    const std::filesystem::path& path,
    const std::vector<std::byte>& data) {
    std::error_code error;
    const auto parent = path.parent_path();
    if (parent.empty() || !std::filesystem::is_directory(parent, error) || error) {
        return ExclusiveWriteResult::Failed;
    }

#if defined(_WIN32)
    const auto handle = CreateFileW(
        path.c_str(),
        GENERIC_WRITE,
        0,
        nullptr,
        CREATE_NEW,
        FILE_ATTRIBUTE_NORMAL,
        nullptr);
    if (handle == INVALID_HANDLE_VALUE) {
        return GetLastError() == ERROR_FILE_EXISTS || GetLastError() == ERROR_ALREADY_EXISTS
            ? ExclusiveWriteResult::Exists
            : ExclusiveWriteResult::Failed;
    }

    bool succeeded = true;
    std::size_t offset = 0;
    while (offset < data.size()) {
        const auto remaining = data.size() - offset;
        const auto chunk_size = static_cast<DWORD>(std::min<std::size_t>(remaining, MAXDWORD));
        DWORD written = 0;
        if (WriteFile(
                handle,
                reinterpret_cast<const std::uint8_t*>(data.data()) + offset,
                chunk_size,
                &written,
                nullptr) == 0
            || written != chunk_size) {
            succeeded = false;
            break;
        }
        offset += written;
    }

    if (CloseHandle(handle) == 0) {
        succeeded = false;
    }
    if (!succeeded) {
        DeleteFileW(path.c_str());
        return ExclusiveWriteResult::Failed;
    }
#else
    const auto descriptor = open(path.c_str(), O_CREAT | O_EXCL | O_WRONLY, 0666);
    if (descriptor < 0) {
        return errno == EEXIST
            ? ExclusiveWriteResult::Exists
            : ExclusiveWriteResult::Failed;
    }

    bool succeeded = true;
    std::size_t offset = 0;
    while (offset < data.size()) {
        const auto written = write(
            descriptor,
            reinterpret_cast<const std::uint8_t*>(data.data()) + offset,
            data.size() - offset);
        if (written <= 0) {
            succeeded = false;
            break;
        }
        offset += static_cast<std::size_t>(written);
    }

    if (close(descriptor) != 0) {
        succeeded = false;
    }
    if (!succeeded) {
        unlink(path.c_str());
        return ExclusiveWriteResult::Failed;
    }
#endif

    return ExclusiveWriteResult::Success;
}

[[nodiscard]] NativeExportFileStatus write_encoded_output(
    const watermark::core::EncodedImage& encoded,
    const watermark::core::NativeOutputImage& output) {
    switch (write_new_binary_file(path_from_utf8(output.path), encoded.data)) {
    case ExclusiveWriteResult::Success:
        return NATIVE_EXPORT_FILE_STATUS_SUCCESS;
    case ExclusiveWriteResult::Exists:
        return NATIVE_EXPORT_FILE_STATUS_OUTPUT_EXISTS;
    case ExclusiveWriteResult::Failed:
    default:
        return NATIVE_EXPORT_FILE_STATUS_OUTPUT_WRITE_FAILED;
    }
}

[[nodiscard]] NativeExportFileStatus encode_and_write_output(
    const watermark::core::DecodedImage& rendered,
    const watermark::core::NativeOutputImage& output) {
    using watermark::core::NativeImageFormat;

    switch (output.format) {
    case NativeImageFormat::Jpeg: {
        if (!output.jpeg_quality.has_value()) {
            return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
        }

        const auto prepared = watermark::core::prepare_for_jpeg(rendered);
        if (!prepared.succeeded()) {
            return NATIVE_EXPORT_FILE_STATUS_ENCODE_FAILED;
        }

        const watermark::core::JpegEncoder encoder;
        const auto encoded = encoder.encode(
            prepared.value(),
            watermark::core::JpegEncodeOptions { .quality = *output.jpeg_quality });
        return encoded.succeeded()
            ? write_encoded_output(encoded.value(), output)
            : NATIVE_EXPORT_FILE_STATUS_ENCODE_FAILED;
    }
    case NativeImageFormat::Png: {
        if (output.jpeg_quality.has_value()) {
            return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
        }

        const watermark::core::PngEncoder encoder;
        const auto encoded = encoder.encode(
            rendered,
            watermark::core::PngEncodeOptions {
                .compression_level = 1,
                .output_bit_depth = watermark::core::PngOutputBitDepth::Eight,
                .dither_16bit_to_8bit = true,
                .filter_strategy = watermark::core::PngFilterStrategy::Average,
            });
        return encoded.succeeded()
            ? write_encoded_output(encoded.value(), output)
            : NATIVE_EXPORT_FILE_STATUS_ENCODE_FAILED;
    }
    default:
        return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
    }
}

}  // namespace

extern "C" int32_t create_test_frame(
    uint32_t width,
    uint32_t height,
    uint32_t row_padding_bytes,
    NativePreviewFrame* output) noexcept {
    if (output == nullptr || width == 0 || height == 0) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = {};

    std::uint64_t tight_row_stride = 0;
    std::uint64_t row_stride = 0;
    std::uint64_t data_size = 0;
    if (!try_multiply(width, 4U, &tight_row_stride)
        || !try_add(tight_row_stride, row_padding_bytes, &row_stride)
        || !try_multiply(row_stride, height, &data_size)
        || !fits_size_t(row_stride)
        || !fits_size_t(data_size)) {
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    }

    try {
        auto owner = std::make_unique<PreviewFrameOwner>(static_cast<std::size_t>(data_size));
        owner->fill_test_pattern(width, height, row_stride);

        const NativePreviewFrame frame {
            .width = width,
            .height = height,
            .pixel_format = PREVIEW_PIXEL_FORMAT_BGRA8,
            .alpha_mode = PREVIEW_ALPHA_MODE_PREMULTIPLIED,
            .row_stride = row_stride,
            .data = owner->data(),
            .data_size = data_size,
            .frame_handle = owner.get(),
        };
        if (validate(frame) != PREVIEW_FRAME_STATUS_SUCCESS) {
            return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
        }

        *output = frame;
        static_cast<void>(owner.release());
        return PREVIEW_FRAME_STATUS_SUCCESS;
    } catch (const std::bad_alloc&) {
        return PREVIEW_FRAME_STATUS_ALLOCATION_FAILED;
    } catch (...) {
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }
}

extern "C" int32_t create_preview_frame(
    const NativePreviewRenderRequest* request,
    NativePreviewFrame* output) noexcept {
    if (request == nullptr || output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = {};

    PreparedPixelInput input {};
    if (validate_render_request(*request, &input) != PREVIEW_FRAME_STATUS_SUCCESS) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    try {
        const auto composition = watermark::core::parse_native_preview_composition(
            std::string_view(
                reinterpret_cast<const char*>(request->composition_json_utf8),
                input.composition_json_size),
            watermark::core::NativePixelSize {
                .width = static_cast<std::int32_t>(request->width),
                .height = static_cast<std::int32_t>(request->height),
            });
        if (!composition.succeeded()) {
            return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
        }

        const auto source = copy_prepared_source(*request, input);
        return render_decoded_source(source, *composition.composition, output);
    } catch (const std::bad_alloc&) {
        return PREVIEW_FRAME_STATUS_ALLOCATION_FAILED;
    } catch (const std::overflow_error&) {
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    } catch (const std::invalid_argument&) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    } catch (...) {
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }
}

extern "C" int32_t create_preview_frame_from_file(
    const NativePreviewFileRenderRequest* request,
    NativePreviewFrame* output) noexcept {
    if (request == nullptr || output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = {};

    PreviewFileInput input {};
    if (validate_file_render_request(*request, &input) != PREVIEW_FRAME_STATUS_SUCCESS) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    try {
        const auto decoded = decode_source_file(
            input.source_image_format,
            input.source_path_size,
            request->source_path_utf8);
        if (!decoded.succeeded()) {
            return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
        }

        const auto& source = decoded.value();
        if (source.pixels().width() > static_cast<std::size_t>(std::numeric_limits<std::int32_t>::max())
            || source.pixels().height() > static_cast<std::size_t>(std::numeric_limits<std::int32_t>::max())) {
            return PREVIEW_FRAME_STATUS_OVERFLOW;
        }

        const auto composition = watermark::core::parse_native_preview_composition(
            std::string_view(
                reinterpret_cast<const char*>(request->composition_json_utf8),
                input.composition_json_size),
            watermark::core::NativePixelSize {
                .width = static_cast<std::int32_t>(source.pixels().width()),
                .height = static_cast<std::int32_t>(source.pixels().height()),
            });
        if (!composition.succeeded()) {
            return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
        }

        return render_decoded_source(source, *composition.composition, output);
    } catch (const std::bad_alloc&) {
        return PREVIEW_FRAME_STATUS_ALLOCATION_FAILED;
    } catch (const std::overflow_error&) {
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    } catch (const std::invalid_argument&) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    } catch (...) {
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }
}

extern "C" int32_t create_preview_proxy(
    const NativePreviewProxyRequest* request,
    NativePreviewProxy* output) noexcept {
    if (request == nullptr || output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = {};

    PreviewProxyInput input {};
    if (validate_proxy_request(*request, &input) != PREVIEW_FRAME_STATUS_SUCCESS) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    try {
        auto decoded = decode_source_file(
            input.source_image_format,
            input.source_path_size,
            request->source_path_utf8,
            input.target_long_edge);
        if (!decoded.succeeded()) {
            return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
        }

        auto proxy_source = prepare_proxy_source(
            std::move(decoded).take_value(),
            input.orientation,
            input.target_long_edge);
        const auto& proxy_pixels = proxy_source.pixels();
        if (proxy_pixels.width() == 0
            || proxy_pixels.height() == 0
            || proxy_pixels.width() > std::numeric_limits<std::uint32_t>::max()
            || proxy_pixels.height() > std::numeric_limits<std::uint32_t>::max()) {
            return PREVIEW_FRAME_STATUS_OVERFLOW;
        }

        const auto proxy_width = static_cast<std::uint32_t>(proxy_pixels.width());
        const auto proxy_height = static_cast<std::uint32_t>(proxy_pixels.height());

        auto owner = std::make_unique<PreviewProxyOwner>(
            std::move(proxy_source),
            input.source_image_format,
            input.color_configuration);
        *output = NativePreviewProxy {
            .width = proxy_width,
            .height = proxy_height,
            .source_image_format = request->source_image_format,
            .color_configuration = input.color_configuration,
            .proxy_handle = owner.get(),
        };
        static_cast<void>(owner.release());
        return PREVIEW_FRAME_STATUS_SUCCESS;
    } catch (const std::bad_alloc&) {
        return PREVIEW_FRAME_STATUS_ALLOCATION_FAILED;
    } catch (const std::overflow_error&) {
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    } catch (const std::invalid_argument&) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    } catch (...) {
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }
}

extern "C" int32_t create_preview_frame_from_proxy(
    const NativePreviewProxyRenderRequest* request,
    NativePreviewFrame* output) noexcept {
    if (request == nullptr || output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = {};

    PreviewProxyRenderInput input {};
    if (validate_proxy_render_request(*request, &input) != PREVIEW_FRAME_STATUS_SUCCESS) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    try {
        const auto& source = input.proxy_owner->source();
        if (source.pixels().width() > static_cast<std::size_t>(std::numeric_limits<std::int32_t>::max())
            || source.pixels().height() > static_cast<std::size_t>(std::numeric_limits<std::int32_t>::max())) {
            return PREVIEW_FRAME_STATUS_OVERFLOW;
        }

        const auto composition = watermark::core::parse_native_preview_composition(
            std::string_view(
                reinterpret_cast<const char*>(request->composition_json_utf8),
                input.composition_json_size),
            watermark::core::NativePixelSize {
                .width = static_cast<std::int32_t>(source.pixels().width()),
                .height = static_cast<std::int32_t>(source.pixels().height()),
            });
        if (!composition.succeeded()) {
            return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
        }

        return render_decoded_source(source, *composition.composition, output);
    } catch (const std::bad_alloc&) {
        return PREVIEW_FRAME_STATUS_ALLOCATION_FAILED;
    } catch (const std::overflow_error&) {
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    } catch (const std::invalid_argument&) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    } catch (...) {
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }
}

extern "C" int32_t validate_preview_frame(const NativePreviewFrame* frame) noexcept {
    if (frame == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    return validate(*frame);
}

extern "C" int32_t get_native_preview_frame_abi_layout(
    NativePreviewFrameAbiLayout* output) noexcept {
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewFrameAbiLayout {
        .struct_size = static_cast<std::uint32_t>(sizeof(NativePreviewFrame)),
        .width_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, width)),
        .height_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, height)),
        .pixel_format_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, pixel_format)),
        .alpha_mode_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, alpha_mode)),
        .row_stride_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, row_stride)),
        .data_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, data)),
        .data_size_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, data_size)),
        .frame_handle_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, frame_handle)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t get_native_preview_render_request_abi_layout(
    NativePreviewRenderRequestAbiLayout* output) noexcept {
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewRenderRequestAbiLayout {
        .struct_size = static_cast<std::uint32_t>(sizeof(NativePreviewRenderRequest)),
        .width_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, width)),
        .height_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, height)),
        .pixel_format_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, pixel_format)),
        .source_image_format_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, source_image_format)),
        .row_stride_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, row_stride)),
        .data_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, data)),
        .data_size_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, data_size)),
        .icc_profile_data_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, icc_profile_data)),
        .icc_profile_size_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, icc_profile_size)),
        .composition_json_utf8_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, composition_json_utf8)),
        .composition_json_size_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, composition_json_size)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t get_native_preview_file_render_request_abi_layout(
    NativePreviewFileRenderRequestAbiLayout* output) noexcept {
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewFileRenderRequestAbiLayout {
        .struct_size = static_cast<std::uint32_t>(sizeof(NativePreviewFileRenderRequest)),
        .source_image_format_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFileRenderRequest, source_image_format)),
        .source_path_utf8_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFileRenderRequest, source_path_utf8)),
        .source_path_size_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFileRenderRequest, source_path_size)),
        .composition_json_utf8_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFileRenderRequest, composition_json_utf8)),
        .composition_json_size_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFileRenderRequest, composition_json_size)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t get_native_preview_proxy_request_abi_layout(
    NativePreviewProxyRequestAbiLayout* output) noexcept {
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewProxyRequestAbiLayout {
        .struct_size = static_cast<std::uint32_t>(sizeof(NativePreviewProxyRequest)),
        .source_image_format_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxyRequest, source_image_format)),
        .orientation_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxyRequest, orientation)),
        .color_configuration_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxyRequest, color_configuration)),
        .target_long_edge_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxyRequest, target_long_edge)),
        .source_path_utf8_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxyRequest, source_path_utf8)),
        .source_path_size_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxyRequest, source_path_size)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t get_native_preview_proxy_abi_layout(
    NativePreviewProxyAbiLayout* output) noexcept {
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewProxyAbiLayout {
        .struct_size = static_cast<std::uint32_t>(sizeof(NativePreviewProxy)),
        .width_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxy, width)),
        .height_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxy, height)),
        .source_image_format_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxy, source_image_format)),
        .color_configuration_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxy, color_configuration)),
        .proxy_handle_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxy, proxy_handle)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t get_native_preview_proxy_render_request_abi_layout(
    NativePreviewProxyRenderRequestAbiLayout* output) noexcept {
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewProxyRenderRequestAbiLayout {
        .struct_size = static_cast<std::uint32_t>(sizeof(NativePreviewProxyRenderRequest)),
        .proxy_handle_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxyRenderRequest, proxy_handle)),
        .composition_json_utf8_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxyRenderRequest, composition_json_utf8)),
        .composition_json_size_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxyRenderRequest, composition_json_size)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t export_rendered_file(
    const NativeExportFileRequest* request) noexcept {
    if (request == nullptr) {
        return NATIVE_EXPORT_FILE_STATUS_INVALID_ARGUMENT;
    }
    if (!is_valid_orientation(request->orientation)
        || request->render_request_json_utf8 == nullptr
        || request->render_request_json_size == 0
        || !fits_size_t(request->render_request_json_size)) {
        return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
    }

    try {
        const auto parsed = watermark::core::parse_native_render_request(
            watermark::core::RenderRequestEnvelope {
                .contract_version = watermark::core::k_render_contract_version,
                .encoding = watermark::core::RenderRequestEncoding::JsonUtf8,
                .payload = reinterpret_cast<const std::byte*>(request->render_request_json_utf8),
                .payload_size = static_cast<std::size_t>(request->render_request_json_size),
            });
        if (!parsed.succeeded()) {
            return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
        }

        const auto& render_request = *parsed.request;
        const auto& input_path = render_request.input.path;
        auto decoded = decode_source_file(
            render_request.input.format,
            input_path.size(),
            reinterpret_cast<const std::uint8_t*>(input_path.data()));
        if (!decoded.succeeded()) {
            return NATIVE_EXPORT_FILE_STATUS_INPUT_FAILED;
        }

        auto source = orient_source(
            std::move(decoded).take_value(),
            request->orientation);
        const auto expected_format = render_request.input.format;
        if (source.source_format() != expected_format
            || source.pixels().width() != static_cast<std::size_t>(render_request.input.pixel_size.width)
            || source.pixels().height() != static_cast<std::size_t>(render_request.input.pixel_size.height)) {
            return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
        }

        const watermark::core::RasterFrameRenderer renderer;
        const auto rendered = renderer.render(source, render_request.composition);
        if (!rendered.succeeded()) {
            return NATIVE_EXPORT_FILE_STATUS_RENDER_FAILED;
        }

        return encode_and_write_output(rendered.value(), render_request.output);
    } catch (const std::bad_alloc&) {
        return NATIVE_EXPORT_FILE_STATUS_ALLOCATION_FAILED;
    } catch (const std::overflow_error&) {
        return NATIVE_EXPORT_FILE_STATUS_OVERFLOW;
    } catch (const std::invalid_argument&) {
        return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
    } catch (...) {
        return NATIVE_EXPORT_FILE_STATUS_INTERNAL_ERROR;
    }
}

extern "C" int32_t get_native_export_file_request_abi_layout(
    NativeExportFileRequestAbiLayout* output) noexcept {
    if (output == nullptr) {
        return NATIVE_EXPORT_FILE_STATUS_INVALID_ARGUMENT;
    }

    *output = NativeExportFileRequestAbiLayout {
        .struct_size = static_cast<std::uint32_t>(sizeof(NativeExportFileRequest)),
        .orientation_offset = static_cast<std::uint32_t>(offsetof(NativeExportFileRequest, orientation)),
        .render_request_json_utf8_offset = static_cast<std::uint32_t>(offsetof(NativeExportFileRequest, render_request_json_utf8)),
        .render_request_json_size_offset = static_cast<std::uint32_t>(offsetof(NativeExportFileRequest, render_request_json_size)),
    };
    return NATIVE_EXPORT_FILE_STATUS_SUCCESS;
}

extern "C" void release_preview_frame(FrameHandle frame_handle) noexcept {
    delete static_cast<PreviewFrameOwner*>(frame_handle);
}

extern "C" void release_preview_proxy(PreviewProxyHandle proxy_handle) noexcept {
    delete static_cast<PreviewProxyOwner*>(proxy_handle);
}
