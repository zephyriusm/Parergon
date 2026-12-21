#include "watermark_renderer/preview_frame_api.h"
#include "watermark_renderer/export_file_api.h"

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <limits>
#include <memory>
#include <new>
#include <optional>
#include <stdexcept>
#include <string>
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

#include "preview_frame_owner.h"
#include "preview_image_operations.h"
#include "watermark_core/color_management.h"
#include "watermark_core/decoded_image.h"
#include "watermark_core/diagnostics.h"
#include "watermark_core/jpeg_decoder.h"
#include "watermark_core/jpeg_encoder.h"
#include "watermark_core/layered_frame_renderer.h"
#include "watermark_core/native_render_request.h"
#include "watermark_core/png_decoder.h"
#include "watermark_core/png_encoder.h"
#include "watermark_core/raster_frame_renderer.h"
#include "watermark_core/render_contract.h"

namespace {

namespace diag = watermark::core::diag;

[[nodiscard]] std::string
format_parse_error(const watermark::core::NativeRenderRequestParseError &error)
{
    if (error.path.empty()) {
        return error.message.empty() ? "Invalid native render contract JSON." : error.message;
    }
    return error.path + ": " + error.message;
}

using watermark::renderer::detail::pack_bgra8_premultiplied;
using watermark::renderer::detail::PreviewFrameOwner;
using watermark::renderer::detail::read_channel;
using watermark::renderer::detail::write_channel;
using DiagnosticClock = std::chrono::steady_clock;

[[nodiscard]] std::uint64_t elapsed_microseconds(DiagnosticClock::time_point started) noexcept
{
    return static_cast<std::uint64_t>(
        std::chrono::duration_cast<std::chrono::microseconds>(DiagnosticClock::now() - started)
            .count());
}

void copy_raster_diagnostics(const watermark::core::RasterFrameRenderTiming &timing,
                             NativePreviewDiagnostics                       &statistics) noexcept
{
    statistics.canvas_allocate_microseconds       = timing.canvas_allocate_microseconds;
    statistics.canvas_clear_microseconds          = timing.canvas_clear_microseconds;
    statistics.background_cover_microseconds      = timing.background_cover_microseconds;
    statistics.background_blur_microseconds       = timing.background_blur_microseconds;
    statistics.background_downsample_microseconds = timing.background_downsample_microseconds;
    statistics.background_gaussian_horizontal_microseconds =
        timing.background_gaussian_horizontal_microseconds;
    statistics.background_gaussian_vertical_microseconds =
        timing.background_gaussian_vertical_microseconds;
    statistics.background_upsample_microseconds = timing.background_upsample_microseconds;
    statistics.photo_prepare_microseconds       = timing.photo_prepare_microseconds;
    statistics.source_place_microseconds        = timing.source_place_microseconds;
    statistics.border_render_microseconds       = timing.border_render_microseconds;
    statistics.shadow_microseconds              = timing.shadow_microseconds;
    statistics.content_render_microseconds      = timing.content_render_microseconds;
    statistics.text_measure_microseconds        = timing.text_measure_microseconds;
    statistics.text_rasterize_microseconds      = timing.text_rasterize_microseconds;
    statistics.text_composite_microseconds      = timing.text_composite_microseconds;
    statistics.logo_decode_microseconds         = timing.logo_decode_microseconds;
    statistics.logo_resize_microseconds         = timing.logo_resize_microseconds;
    statistics.logo_composite_microseconds      = timing.logo_composite_microseconds;
    statistics.connector_render_microseconds    = timing.connector_render_microseconds;
    statistics.base_clone_microseconds          = timing.base_clone_microseconds;
    statistics.color_transform_microseconds     = timing.color_transform_microseconds;
    // Inclusive parents account for their children exactly once. This residual
    // also includes validation, cache lookup/locking and renderer setup.
    const auto accounted = timing.canvas_allocate_microseconds + timing.canvas_clear_microseconds
                           + timing.background_cover_microseconds
                           + timing.background_blur_microseconds + timing.source_place_microseconds
                           + timing.border_render_microseconds + timing.shadow_microseconds
                           + timing.content_render_microseconds + timing.base_clone_microseconds;
    statistics.raster_other_microseconds = statistics.raster_render_microseconds > accounted
                                               ? statistics.raster_render_microseconds - accounted
                                               : 0U;
}

void copy_photo_diagnostics(const watermark::core::ColorCompositeTiming &timing,
                            NativePreviewPhotoCompositeStatistics       &statistics) noexcept
{
    statistics.profile_resolve_microseconds    = timing.profile_resolve_microseconds;
    statistics.transform_create_microseconds   = timing.transform_create_microseconds;
    statistics.alpha_scan_microseconds         = timing.alpha_scan_microseconds;
    statistics.source_to_xyz_microseconds      = timing.source_to_xyz_microseconds;
    statistics.destination_to_xyz_microseconds = timing.destination_to_xyz_microseconds;
    statistics.blend_microseconds              = timing.blend_microseconds;
    statistics.from_xyz_microseconds           = timing.from_xyz_microseconds;
    statistics.copy_microseconds               = timing.copy_microseconds;
    statistics.opaque_rows                     = timing.opaque_rows;
    statistics.transparent_rows                = timing.transparent_rows;
    statistics.mixed_rows                      = timing.mixed_rows;
}

class PreviewProxyOwner final {
public:
    PreviewProxyOwner(watermark::core::DecodedImage source,
                      watermark::core::ImageFormat  source_image_format,
                      std::uint32_t                 color_configuration) noexcept
        : source_(std::move(source)),
          source_image_format_(source_image_format),
          color_configuration_(color_configuration),
          layers_(source_)
    {}

    [[nodiscard]] const watermark::core::DecodedImage &source() const noexcept
    {
        return source_;
    }

    [[nodiscard]] watermark::core::ImageFormat source_image_format() const noexcept
    {
        return source_image_format_;
    }

    [[nodiscard]] std::uint32_t color_configuration() const noexcept
    {
        return color_configuration_;
    }

    [[nodiscard]] watermark::core::LayeredFrameRenderer &layers() noexcept
    {
        return layers_;
    }

private:
    watermark::core::DecodedImage         source_;
    watermark::core::ImageFormat          source_image_format_;
    std::uint32_t                         color_configuration_;
    watermark::core::LayeredFrameRenderer layers_;
};

[[nodiscard]] bool
try_multiply(std::uint64_t left, std::uint64_t right, std::uint64_t *output) noexcept
{
    if (left != 0 && right > std::numeric_limits<std::uint64_t>::max() / left) {
        return false;
    }

    *output = left * right;
    return true;
}

[[nodiscard]] bool try_add(std::uint64_t left, std::uint64_t right, std::uint64_t *output) noexcept
{
    if (right > std::numeric_limits<std::uint64_t>::max() - left) {
        return false;
    }

    *output = left + right;
    return true;
}

[[nodiscard]] bool fits_size_t(std::uint64_t value) noexcept
{
    return value <= static_cast<std::uint64_t>(std::numeric_limits<std::size_t>::max());
}

struct PreparedPixelInput {
    watermark::core::PixelFormat pixel_format;
    watermark::core::ImageFormat source_image_format;
    std::size_t                  width;
    std::size_t                  height;
    std::size_t                  row_stride;
    std::size_t                  icc_profile_size;
    std::size_t                  composition_json_size;
};

struct PreviewFileInput {
    watermark::core::ImageFormat source_image_format;
    std::size_t                  source_path_size;
    std::size_t                  composition_json_size;
};

struct PreviewProxyInput {
    watermark::core::ImageFormat source_image_format;
    std::uint32_t                orientation;
    std::uint32_t                color_configuration;
    std::uint32_t                target_long_edge;
    std::size_t                  source_path_size;
};

struct PreviewProxyRenderInput {
    PreviewProxyOwner *proxy_owner;
    std::size_t        composition_json_size;
};

[[nodiscard]] std::optional<watermark::core::PixelFormat>
to_core_pixel_format(std::uint32_t pixel_format) noexcept
{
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

[[nodiscard]] std::optional<watermark::core::ImageFormat>
to_core_image_format(std::uint32_t source_image_format) noexcept
{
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

[[nodiscard]] bool is_valid_orientation(std::uint32_t orientation) noexcept
{
    return orientation >= PREVIEW_IMAGE_ORIENTATION_NORMAL
           && orientation <= PREVIEW_IMAGE_ORIENTATION_ROTATE_90_COUNTERCLOCKWISE;
}

[[nodiscard]] bool is_valid_color_configuration(std::uint32_t color_configuration) noexcept
{
    return color_configuration == PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB;
}

[[nodiscard]] PreviewFrameStatus
validate_render_request(const NativePreviewRenderRequest &request,
                        PreparedPixelInput               *prepared_input) noexcept
{
    if (prepared_input == nullptr || request.width == 0 || request.height == 0
        || request.width > static_cast<std::uint32_t>(std::numeric_limits<std::int32_t>::max())
        || request.height > static_cast<std::uint32_t>(std::numeric_limits<std::int32_t>::max())
        || request.data == nullptr || request.composition_json_utf8 == nullptr
        || request.composition_json_size == 0) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    const auto pixel_format        = to_core_pixel_format(request.pixel_format);
    const auto source_image_format = to_core_image_format(request.source_image_format);
    if (!pixel_format.has_value() || !source_image_format.has_value()) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    const auto    format_info        = watermark::core::get_pixel_format_info(*pixel_format);
    std::uint64_t minimum_row_stride = 0;
    std::uint64_t minimum_data_size  = 0;
    if (format_info.bytes_per_pixel == 0
        || !try_multiply(request.width, format_info.bytes_per_pixel, &minimum_row_stride)
        || request.row_stride < minimum_row_stride
        || !try_multiply(request.row_stride, request.height, &minimum_data_size)
        || request.data_size < minimum_data_size
        || (request.icc_profile_size != 0 && request.icc_profile_data == nullptr)
        || !fits_size_t(request.row_stride) || !fits_size_t(minimum_data_size)
        || !fits_size_t(request.icc_profile_size) || !fits_size_t(request.composition_json_size)) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    *prepared_input = PreparedPixelInput{
        .pixel_format          = *pixel_format,
        .source_image_format   = *source_image_format,
        .width                 = static_cast<std::size_t>(request.width),
        .height                = static_cast<std::size_t>(request.height),
        .row_stride            = static_cast<std::size_t>(request.row_stride),
        .icc_profile_size      = static_cast<std::size_t>(request.icc_profile_size),
        .composition_json_size = static_cast<std::size_t>(request.composition_json_size),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

[[nodiscard]] PreviewFrameStatus
validate_file_render_request(const NativePreviewFileRenderRequest &request,
                             PreviewFileInput                     *file_input) noexcept
{
    if (file_input == nullptr || request.source_path_utf8 == nullptr
        || request.source_path_size == 0 || request.composition_json_utf8 == nullptr
        || request.composition_json_size == 0 || !fits_size_t(request.source_path_size)
        || !fits_size_t(request.composition_json_size)) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    const auto source_image_format = to_core_image_format(request.source_image_format);
    if (!source_image_format.has_value()) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    *file_input = PreviewFileInput{
        .source_image_format   = *source_image_format,
        .source_path_size      = static_cast<std::size_t>(request.source_path_size),
        .composition_json_size = static_cast<std::size_t>(request.composition_json_size),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

[[nodiscard]] PreviewFrameStatus validate_proxy_request(const NativePreviewProxyRequest &request,
                                                        PreviewProxyInput *proxy_input) noexcept
{
    if (proxy_input == nullptr || request.source_path_utf8 == nullptr
        || request.source_path_size == 0 || !fits_size_t(request.source_path_size)
        || !is_valid_orientation(request.orientation)
        || !is_valid_color_configuration(request.color_configuration)) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    const auto source_image_format = to_core_image_format(request.source_image_format);
    if (!source_image_format.has_value()) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    *proxy_input = PreviewProxyInput{
        .source_image_format = *source_image_format,
        .orientation         = request.orientation,
        .color_configuration = request.color_configuration,
        .target_long_edge    = request.target_long_edge,
        .source_path_size    = static_cast<std::size_t>(request.source_path_size),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

[[nodiscard]] PreviewFrameStatus
validate_proxy_render_request(const NativePreviewProxyRenderRequest &request,
                              PreviewProxyRenderInput               *proxy_input) noexcept
{
    if (proxy_input == nullptr || request.proxy_handle == nullptr
        || request.composition_json_utf8 == nullptr || request.composition_json_size == 0
        || !fits_size_t(request.composition_json_size)) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    *proxy_input = PreviewProxyRenderInput{
        .proxy_owner           = static_cast<PreviewProxyOwner *>(request.proxy_handle),
        .composition_json_size = static_cast<std::size_t>(request.composition_json_size),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

[[nodiscard]] watermark::core::DecodedImage
copy_prepared_source(const NativePreviewRenderRequest &request, const PreparedPixelInput &input)
{
    auto       pixels = watermark::core::PixelBuffer(input.width, input.height, input.pixel_format);
    const auto tight_row_stride = pixels.tight_row_stride();
    for (std::size_t y = 0; y < input.height; ++y) {
        const auto source_offset = y * input.row_stride;
        const auto destination   = pixels.row(y);
        std::memcpy(destination.data(), request.data + source_offset, tight_row_stride);
    }

    std::optional<watermark::core::ColorProfile> color_profile;
    if (input.icc_profile_size != 0) {
        watermark::core::ColorProfile profile;
        profile.icc_data.resize(input.icc_profile_size);
        std::memcpy(profile.icc_data.data(), request.icc_profile_data, input.icc_profile_size);
        color_profile = std::move(profile);
    }

    return watermark::core::DecodedImage(
        std::move(pixels), input.source_image_format, std::move(color_profile));
}

[[nodiscard]] watermark::core::ImageResult<watermark::core::DecodedImage>
decode_source_file(watermark::core::ImageFormat source_image_format,
                   std::size_t                  source_path_size,
                   const std::uint8_t          *source_path_bytes,
                   std::uint32_t                target_long_edge = 0U)
{
    if (source_path_bytes == nullptr || source_path_size == 0) {
        throw std::invalid_argument("Preview source path is required.");
    }

    const auto source_path_utf8 =
        std::u8string(reinterpret_cast<const char8_t *>(source_path_bytes), source_path_size);
    const auto                     source_path = std::filesystem::path(source_path_utf8);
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
            throw std::invalid_argument(
                "Preview rendering does not support this source image format.");
    }
}

[[nodiscard]] watermark::core::DecodedImage orient_source(watermark::core::DecodedImage source,
                                                          std::uint32_t                 orientation)
{
    return watermark::renderer::detail::orient_source(std::move(source),
                                                      orientation,
                                                      "Preview proxy source pixels are invalid.",
                                                      "Preview image orientation is invalid.");
}

[[nodiscard]] std::pair<std::size_t, std::size_t>
resolve_proxy_size(const watermark::core::PixelBuffer &source, std::uint32_t target_long_edge)
{
    if (source.width() == 0 || source.height() == 0) {
        throw std::invalid_argument("Preview proxy source dimensions are invalid.");
    }

    const auto source_long_edge = std::max(source.width(), source.height());
    if (target_long_edge == 0U || target_long_edge >= source_long_edge) {
        return {source.width(), source.height()};
    }

    std::uint64_t width_product  = 0;
    std::uint64_t height_product = 0;
    if (!try_multiply(source.width(), target_long_edge, &width_product)
        || !try_multiply(source.height(), target_long_edge, &height_product)
        || width_product > std::numeric_limits<std::size_t>::max() - (source_long_edge / 2U)
        || height_product > std::numeric_limits<std::size_t>::max() - (source_long_edge / 2U)) {
        throw std::overflow_error("Preview proxy dimensions overflow the native address space.");
    }

    const auto target_width = std::max<std::size_t>(
        1U, static_cast<std::size_t>((width_product + (source_long_edge / 2U)) / source_long_edge));
    const auto target_height = std::max<std::size_t>(
        1U,
        static_cast<std::size_t>((height_product + (source_long_edge / 2U)) / source_long_edge));
    return {target_width, target_height};
}

[[nodiscard]] watermark::core::DecodedImage
resize_source(const watermark::core::DecodedImage &source,
              std::size_t                          target_width,
              std::size_t                          target_height)
{
    const auto &source_pixels = source.pixels();
    const auto  format        = source_pixels.format_info();
    if (target_width == source_pixels.width() && target_height == source_pixels.height()) {
        throw std::invalid_argument(
            "Preview proxy resize must only be called for changed dimensions.");
    }

    if (source_pixels.is_empty() || source_pixels.width() == 0 || source_pixels.height() == 0
        || (format.channel_count != 3 && format.channel_count != 4)
        || (format.bits_per_channel != 8 && format.bits_per_channel != 16)
        || format.bytes_per_pixel == 0) {
        throw std::invalid_argument("Preview proxy resize requires RGB/RGBA 8/16-bit pixels.");
    }

    watermark::core::PixelBuffer target(target_width, target_height, source_pixels.format());
    const auto                   max_sample = format.bits_per_channel == 8 ? 255.0 : 65535.0;
    for (std::size_t y = 0; y < target_height; ++y) {
        const auto source_y =
            ((static_cast<double>(y) + 0.5) * static_cast<double>(source_pixels.height())
             / static_cast<double>(target_height))
            - 0.5;
        const auto y0_unclamped = static_cast<std::int64_t>(std::floor(source_y));
        const auto y0           = static_cast<std::size_t>(std::clamp<std::int64_t>(
            y0_unclamped, 0, static_cast<std::int64_t>(source_pixels.height() - 1U)));
        const auto y1           = std::min(y0 + 1U, source_pixels.height() - 1U);
        const auto y_weight     = source_y - static_cast<double>(y0_unclamped);
        for (std::size_t x = 0; x < target_width; ++x) {
            const auto source_x =
                ((static_cast<double>(x) + 0.5) * static_cast<double>(source_pixels.width())
                 / static_cast<double>(target_width))
                - 0.5;
            const auto x0_unclamped = static_cast<std::int64_t>(std::floor(source_x));
            const auto x0           = static_cast<std::size_t>(std::clamp<std::int64_t>(
                x0_unclamped, 0, static_cast<std::int64_t>(source_pixels.width() - 1U)));
            const auto x1           = std::min(x0 + 1U, source_pixels.width() - 1U);
            const auto x_weight     = source_x - static_cast<double>(x0_unclamped);
            const auto sample       = [&](std::size_t channel) {
                const auto top =
                    static_cast<double>(read_channel(source_pixels, x0, y0, channel))
                    + (static_cast<double>(read_channel(source_pixels, x1, y0, channel))
                       - static_cast<double>(read_channel(source_pixels, x0, y0, channel)))
                          * x_weight;
                const auto bottom =
                    static_cast<double>(read_channel(source_pixels, x0, y1, channel))
                    + (static_cast<double>(read_channel(source_pixels, x1, y1, channel))
                       - static_cast<double>(read_channel(source_pixels, x0, y1, channel)))
                          * x_weight;
                return top + ((bottom - top) * y_weight);
            };

            if (format.has_alpha) {
                const auto alpha = std::clamp(sample(3U), 0.0, max_sample);
                for (std::size_t channel = 0; channel < 3U; ++channel) {
                    const auto premultiplied = [&](std::size_t sample_x, std::size_t sample_y) {
                        return static_cast<double>(
                                   read_channel(source_pixels, sample_x, sample_y, channel))
                               * static_cast<double>(
                                   read_channel(source_pixels, sample_x, sample_y, 3U))
                               / max_sample;
                    };
                    const auto top = premultiplied(x0, y0)
                                     + (premultiplied(x1, y0) - premultiplied(x0, y0)) * x_weight;
                    const auto bottom =
                        premultiplied(x0, y1)
                        + (premultiplied(x1, y1) - premultiplied(x0, y1)) * x_weight;
                    const auto color =
                        alpha > 0.0
                            ? std::clamp((top + ((bottom - top) * y_weight)) * max_sample / alpha,
                                         0.0,
                                         max_sample)
                            : 0.0;
                    write_channel(
                        target, x, y, channel, static_cast<std::uint16_t>(std::lround(color)));
                }
                write_channel(target, x, y, 3U, static_cast<std::uint16_t>(std::lround(alpha)));
            } else {
                for (std::size_t channel = 0; channel < 3U; ++channel) {
                    write_channel(target,
                                  x,
                                  y,
                                  channel,
                                  static_cast<std::uint16_t>(
                                      std::lround(std::clamp(sample(channel), 0.0, max_sample))));
                }
            }
        }
    }

    return watermark::core::DecodedImage(
        std::move(target), source.source_format(), source.color_profile());
}

[[nodiscard]] watermark::core::DecodedImage
prepare_proxy_source(watermark::core::DecodedImage decoded,
                     std::uint32_t                 orientation,
                     std::uint32_t                 target_long_edge)
{
    auto oriented = orient_source(std::move(decoded), orientation);
    const auto [target_width, target_height] =
        resolve_proxy_size(oriented.pixels(), target_long_edge);
    if (target_width == oriented.pixels().width() && target_height == oriented.pixels().height()) {
        return std::move(oriented);
    }

    return resize_source(oriented, target_width, target_height);
}

[[nodiscard]] bool
convert_to_srgb_bgra_premultiplied(const watermark::core::DecodedImage &rendered,
                                   std::vector<std::uint8_t>           *output_pixels,
                                   NativePreviewDiagnostics            *statistics = nullptr)
{
    if (output_pixels == nullptr) {
        return false;
    }

    const auto &rendered_pixels = rendered.pixels();
    const auto  format          = rendered_pixels.format();
    const auto  format_info     = rendered_pixels.format_info();
    if (rendered_pixels.width() == 0 || rendered_pixels.height() == 0
        || format_info.bytes_per_pixel == 0) {
        return false;
    }

    const watermark::core::PixelBuffer         *srgb_pixels = &rendered_pixels;
    std::optional<watermark::core::PixelBuffer> converted_pixels;
    if (rendered.color_profile().has_value()) {
        const auto icc_started =
            statistics != nullptr ? DiagnosticClock::now() : DiagnosticClock::time_point{};
        const auto source_profile = watermark::core::resolve_image_color_profile(rendered);
        if (!source_profile.succeeded()) {
            diag::report_error("Native.Color", source_profile.error().message);
            return false;
        }
        const auto target_profile = watermark::core::RgbColorProfile::create_srgb();
        if (!target_profile.succeeded()) {
            diag::report_error("Native.Color", target_profile.error().message);
            return false;
        }

        const auto transform = watermark::core::ColorTransform::create(
            source_profile.value(), target_profile.value(), format);
        if (!transform.succeeded()) {
            diag::report_error("Native.Color", transform.error().message);
            return false;
        }

        converted_pixels.emplace(rendered_pixels.width(), rendered_pixels.height(), format);
        const auto conversion = transform.value().apply(rendered_pixels, *converted_pixels);
        if (!conversion.succeeded()) {
            diag::report_error("Native.Color", conversion.error().message);
            return false;
        }

        srgb_pixels = &*converted_pixels;
        if (statistics != nullptr) {
            statistics->output_icc_microseconds = elapsed_microseconds(icc_started);
        }
    }
    // A rendered image without a declared profile is already defined by the
    // core contract as sRGB, so its identity conversion needs no extra raster.

    std::uint64_t row_stride = 0;
    std::uint64_t data_size  = 0;
    if (!try_multiply(srgb_pixels->width(), 4U, &row_stride)
        || !try_multiply(row_stride, srgb_pixels->height(), &data_size)
        || !fits_size_t(data_size)) {
        return false;
    }

    return pack_bgra8_premultiplied(
        *srgb_pixels,
        row_stride,
        static_cast<std::size_t>(data_size),
        *output_pixels,
        statistics != nullptr ? &statistics->output_allocate_microseconds : nullptr,
        statistics != nullptr ? &statistics->output_pack_microseconds : nullptr);
}

[[nodiscard]] PreviewFrameStatus validate(const NativePreviewFrame &frame) noexcept
{
    if (frame.width == 0 || frame.height == 0 || frame.pixel_format != PREVIEW_PIXEL_FORMAT_BGRA8
        || frame.alpha_mode != PREVIEW_ALPHA_MODE_PREMULTIPLIED || frame.data == nullptr
        || frame.frame_handle == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    std::uint64_t minimum_row_stride = 0;
    std::uint64_t minimum_data_size  = 0;
    if (!try_multiply(frame.width, 4U, &minimum_row_stride) || frame.row_stride < minimum_row_stride
        || !try_multiply(frame.row_stride, frame.height, &minimum_data_size)
        || frame.data_size < minimum_data_size) {
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    return PREVIEW_FRAME_STATUS_SUCCESS;
}

[[nodiscard]] PreviewFrameStatus
publish_decoded_frame(const watermark::core::DecodedImage &rendered_image,
                      NativePreviewFrame                  *output,
                      NativePreviewDiagnostics            *statistics = nullptr)
{
    const auto width  = rendered_image.pixels().width();
    const auto height = rendered_image.pixels().height();
    if (width > std::numeric_limits<std::uint32_t>::max()
        || height > std::numeric_limits<std::uint32_t>::max()) {
        diag::report_error("Native.Preview",
                           "Rendered preview frame dimensions exceed uint32 limits.");
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    }

    std::vector<std::uint8_t> output_pixels;
    if (!convert_to_srgb_bgra_premultiplied(rendered_image, &output_pixels, statistics)) {
        if (diag::last_error().empty()) {
            diag::report_error("Native.Preview",
                               "Failed to convert rendered preview pixels to premultiplied sRGB BGRA8.");
        }
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }

    const auto publish_started =
        statistics != nullptr ? DiagnosticClock::now() : DiagnosticClock::time_point{};
    auto                     owner = std::make_unique<PreviewFrameOwner>(std::move(output_pixels));
    const auto               row_stride = static_cast<std::uint64_t>(width) * 4U;
    const NativePreviewFrame frame{
        .width        = static_cast<std::uint32_t>(width),
        .height       = static_cast<std::uint32_t>(height),
        .pixel_format = PREVIEW_PIXEL_FORMAT_BGRA8,
        .alpha_mode   = PREVIEW_ALPHA_MODE_PREMULTIPLIED,
        .row_stride   = row_stride,
        .data         = owner->data(),
        .data_size    = row_stride * height,
        .frame_handle = owner.get(),
    };
    if (validate(frame) != PREVIEW_FRAME_STATUS_SUCCESS) {
        diag::report_error("Native.Preview", "Published preview frame failed ABI self-validation.");
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }

    *output = frame;
    static_cast<void>(owner.release());
    if (statistics != nullptr) {
        statistics->frame_publish_microseconds = elapsed_microseconds(publish_started);
    }
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

[[nodiscard]] PreviewFrameStatus
render_decoded_source(const watermark::core::DecodedImage          &source,
                      const watermark::core::NativeCompositionPlan &composition,
                      NativePreviewFrame                           *output)
{
    const watermark::core::RasterFrameRenderer renderer;
    const auto                                 rendered = renderer.render(source, composition);
    if (!rendered.succeeded()) {
        diag::report_error("Native.Render", rendered.error().message);
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }

    return publish_decoded_frame(rendered.value(), output);
}

enum class ExclusiveWriteResult {
    Success,
    Exists,
    Failed,
};

[[nodiscard]] std::filesystem::path path_from_utf8(const std::string &value)
{
    std::u8string utf8_path;
    utf8_path.reserve(value.size());
    for (const auto byte : value) {
        utf8_path.push_back(static_cast<char8_t>(static_cast<unsigned char>(byte)));
    }

    return std::filesystem::path(utf8_path);
}

[[nodiscard]] ExclusiveWriteResult write_new_binary_file(const std::filesystem::path  &path,
                                                         const std::vector<std::byte> &data,
                                                         std::string                  *failure_detail)
{
    std::error_code error;
    const auto      parent = path.parent_path();
    if (parent.empty() || !std::filesystem::is_directory(parent, error) || error) {
        if (failure_detail != nullptr) {
            *failure_detail = "Output directory does not exist or is inaccessible.";
        }
        return ExclusiveWriteResult::Failed;
    }

#if defined(_WIN32)
    const auto handle = CreateFileW(
        path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (handle == INVALID_HANDLE_VALUE) {
        const auto win_error = GetLastError();
        if (win_error == ERROR_FILE_EXISTS || win_error == ERROR_ALREADY_EXISTS) {
            return ExclusiveWriteResult::Exists;
        }
        if (failure_detail != nullptr) {
            *failure_detail =
                "CreateFileW failed with Win32 error code " + std::to_string(win_error) + ".";
        }
        return ExclusiveWriteResult::Failed;
    }

    bool        succeeded  = true;
    DWORD       write_err  = 0;
    std::size_t offset     = 0;
    while (offset < data.size()) {
        const auto remaining  = data.size() - offset;
        const auto chunk_size = static_cast<DWORD>(std::min<std::size_t>(remaining, MAXDWORD));
        DWORD      written    = 0;
        if (WriteFile(handle,
                      reinterpret_cast<const std::uint8_t *>(data.data()) + offset,
                      chunk_size,
                      &written,
                      nullptr)
                == 0
            || written != chunk_size) {
            write_err = GetLastError();
            succeeded = false;
            break;
        }
        offset += written;
    }

    if (CloseHandle(handle) == 0) {
        if (write_err == 0) {
            write_err = GetLastError();
        }
        succeeded = false;
    }
    if (!succeeded) {
        DeleteFileW(path.c_str());
        if (failure_detail != nullptr) {
            *failure_detail =
                "WriteFile failed with Win32 error code " + std::to_string(write_err) + ".";
        }
        return ExclusiveWriteResult::Failed;
    }
#else
    const auto descriptor = open(path.c_str(), O_CREAT | O_EXCL | O_WRONLY, 0666);
    if (descriptor < 0) {
        const auto open_err = errno;
        if (open_err == EEXIST) {
            return ExclusiveWriteResult::Exists;
        }
        if (failure_detail != nullptr) {
            *failure_detail = "open() failed with errno " + std::to_string(open_err) + ".";
        }
        return ExclusiveWriteResult::Failed;
    }

    bool        succeeded = true;
    int         io_err    = 0;
    std::size_t offset    = 0;
    while (offset < data.size()) {
        const auto written = write(descriptor,
                                   reinterpret_cast<const std::uint8_t *>(data.data()) + offset,
                                   data.size() - offset);
        if (written <= 0) {
            io_err    = errno;
            succeeded = false;
            break;
        }
        offset += static_cast<std::size_t>(written);
    }

    if (close(descriptor) != 0) {
        if (io_err == 0) {
            io_err = errno;
        }
        succeeded = false;
    }
    if (!succeeded) {
        unlink(path.c_str());
        if (failure_detail != nullptr) {
            *failure_detail = "write() failed with errno " + std::to_string(io_err) + ".";
        }
        return ExclusiveWriteResult::Failed;
    }
#endif

    return ExclusiveWriteResult::Success;
}

[[nodiscard]] NativeExportFileStatus
write_encoded_output(const watermark::core::EncodedImage      &encoded,
                     const watermark::core::NativeOutputImage &output)
{
    std::string failure_detail;
    switch (write_new_binary_file(path_from_utf8(output.path), encoded.data, &failure_detail)) {
        case ExclusiveWriteResult::Success:
            return NATIVE_EXPORT_FILE_STATUS_SUCCESS;
        case ExclusiveWriteResult::Exists:
            diag::report_warning(
                "Native.Export", "Output file already exists: " + output.path, true);
            return NATIVE_EXPORT_FILE_STATUS_OUTPUT_EXISTS;
        case ExclusiveWriteResult::Failed:
        default:
            diag::report_error(
                "Native.Export",
                failure_detail.empty() ? ("Failed to write output file: " + output.path)
                                       : (failure_detail + " (" + output.path + ")"));
            return NATIVE_EXPORT_FILE_STATUS_OUTPUT_WRITE_FAILED;
    }
}

[[nodiscard]] NativeExportFileStatus
encode_and_write_output(const watermark::core::DecodedImage      &rendered,
                        const watermark::core::NativeOutputImage &output,
                        std::size_t                              *encoded_byte_count = nullptr)
{
    using watermark::core::NativeImageFormat;

    switch (output.format) {
        case NativeImageFormat::Jpeg: {
            if (!output.jpeg_quality.has_value()) {
                diag::report_error("Native.Contract",
                                   "JPEG export requires an explicit jpegQuality value.");
                return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
            }

            const auto prepared = watermark::core::prepare_for_jpeg(rendered);
            if (!prepared.succeeded()) {
                diag::report_error("Native.Encode", prepared.error().message);
                return NATIVE_EXPORT_FILE_STATUS_ENCODE_FAILED;
            }

            const watermark::core::JpegEncoder encoder;
            const auto                         encoded =
                encoder.encode(prepared.value(),
                               watermark::core::JpegEncodeOptions{.quality = *output.jpeg_quality});
            if (!encoded.succeeded()) {
                diag::report_error("Native.Encode", encoded.error().message);
                return NATIVE_EXPORT_FILE_STATUS_ENCODE_FAILED;
            }
            if (encoded_byte_count != nullptr) {
                *encoded_byte_count = encoded.value().data.size();
            }
            return write_encoded_output(encoded.value(), output);
        }
        case NativeImageFormat::Png: {
            if (output.jpeg_quality.has_value()) {
                diag::report_error("Native.Contract",
                                   "PNG export must not specify a jpegQuality value.");
                return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
            }

            const watermark::core::PngEncoder encoder;
            const auto                        encoded =
                encoder.encode(rendered,
                               watermark::core::PngEncodeOptions{
                                   .compression_level = 1,
                                   .output_bit_depth  = watermark::core::PngOutputBitDepth::Eight,
                                   .dither_16bit_to_8bit = true,
                                   .filter_strategy = watermark::core::PngFilterStrategy::Average,
                               });
            if (!encoded.succeeded()) {
                diag::report_error("Native.Encode", encoded.error().message);
                return NATIVE_EXPORT_FILE_STATUS_ENCODE_FAILED;
            }
            if (encoded_byte_count != nullptr) {
                *encoded_byte_count = encoded.value().data.size();
            }
            return write_encoded_output(encoded.value(), output);
        }
        default:
            diag::report_error("Native.Contract", "Unsupported export output image format.");
            return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
    }
}

} // namespace

extern "C" int32_t create_test_frame(uint32_t            width,
                                     uint32_t            height,
                                     uint32_t            row_padding_bytes,
                                     NativePreviewFrame *output) noexcept
{
    diag::clear_last_error();
    if (output == nullptr || width == 0 || height == 0) {
        diag::report_error("Native.Preview", "Test frame arguments are invalid.");
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = {};

    std::uint64_t tight_row_stride = 0;
    std::uint64_t row_stride       = 0;
    std::uint64_t data_size        = 0;
    if (!try_multiply(width, 4U, &tight_row_stride)
        || !try_add(tight_row_stride, row_padding_bytes, &row_stride)
        || !try_multiply(row_stride, height, &data_size) || !fits_size_t(row_stride)
        || !fits_size_t(data_size)) {
        diag::report_error("Native.Preview", "Test frame dimensions overflow native buffer size.");
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    }

    try {
        auto owner = std::make_unique<PreviewFrameOwner>(static_cast<std::size_t>(data_size));
        owner->fill_test_pattern(width, height, row_stride);

        const NativePreviewFrame frame{
            .width        = width,
            .height       = height,
            .pixel_format = PREVIEW_PIXEL_FORMAT_BGRA8,
            .alpha_mode   = PREVIEW_ALPHA_MODE_PREMULTIPLIED,
            .row_stride   = row_stride,
            .data         = owner->data(),
            .data_size    = data_size,
            .frame_handle = owner.get(),
        };
        if (validate(frame) != PREVIEW_FRAME_STATUS_SUCCESS) {
            diag::report_error("Native.Preview", "Test frame failed ABI self-validation.");
            return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
        }

        *output = frame;
        static_cast<void>(owner.release());
        return PREVIEW_FRAME_STATUS_SUCCESS;
    } catch (const std::bad_alloc &) {
        diag::report_error("Native.Preview", "Not enough memory to allocate test frame.");
        return PREVIEW_FRAME_STATUS_ALLOCATION_FAILED;
    } catch (const std::exception &exception) {
        diag::report_error("Native.Preview", exception.what());
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    } catch (...) {
        diag::report_error("Native.Preview", "Unexpected error while creating test frame.");
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }
}

extern "C" int32_t create_preview_frame(const NativePreviewRenderRequest *request,
                                        NativePreviewFrame               *output) noexcept
{
    diag::clear_last_error();
    if (request == nullptr || output == nullptr) {
        diag::report_error("Native.Preview", "Preview render request or output pointer is null.");
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = {};

    PreparedPixelInput input{};
    if (validate_render_request(*request, &input) != PREVIEW_FRAME_STATUS_SUCCESS) {
        diag::report_error("Native.Contract",
                           "Prepared-pixel preview request violates the C ABI contract.");
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    try {
        const auto composition = watermark::core::parse_native_preview_composition(
            std::string_view(reinterpret_cast<const char *>(request->composition_json_utf8),
                             input.composition_json_size),
            watermark::core::NativePixelSize{
                .width  = static_cast<std::int32_t>(request->width),
                .height = static_cast<std::int32_t>(request->height),
            });
        if (!composition.succeeded()) {
            diag::report_error("Native.Contract", format_parse_error(composition.error));
            return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
        }

        const auto source = copy_prepared_source(*request, input);
        return render_decoded_source(source, *composition.composition, output);
    } catch (const std::bad_alloc &) {
        diag::report_error("Native.Preview", "Not enough memory to render preview frame.");
        return PREVIEW_FRAME_STATUS_ALLOCATION_FAILED;
    } catch (const std::overflow_error &exception) {
        diag::report_error("Native.Preview", exception.what());
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    } catch (const std::invalid_argument &exception) {
        diag::report_error("Native.Contract", exception.what());
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    } catch (const std::exception &exception) {
        diag::report_error("Native.Preview", exception.what());
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    } catch (...) {
        diag::report_error("Native.Preview", "Unexpected native error during preview rendering.");
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }
}

extern "C" uint32_t get_native_render_contract_version(void) noexcept
{
    return watermark::core::k_render_contract_version;
}

extern "C" int32_t create_preview_frame_from_file(const NativePreviewFileRenderRequest *request,
                                                  NativePreviewFrame *output) noexcept
{
    diag::clear_last_error();
    if (request == nullptr || output == nullptr) {
        diag::report_error("Native.Preview",
                           "File preview render request or output pointer is null.");
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = {};

    PreviewFileInput input{};
    if (validate_file_render_request(*request, &input) != PREVIEW_FRAME_STATUS_SUCCESS) {
        diag::report_error("Native.Contract",
                           "File preview render request violates the C ABI contract.");
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    try {
        const auto decoded = decode_source_file(
            input.source_image_format, input.source_path_size, request->source_path_utf8);
        if (!decoded.succeeded()) {
            diag::report_error("Native.Decode", decoded.error().message);
            return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
        }

        const auto &source = decoded.value();
        if (source.pixels().width()
                > static_cast<std::size_t>(std::numeric_limits<std::int32_t>::max())
            || source.pixels().height()
                   > static_cast<std::size_t>(std::numeric_limits<std::int32_t>::max())) {
            diag::report_error("Native.Preview",
                               "Decoded source image dimensions exceed int32 contract limits.");
            return PREVIEW_FRAME_STATUS_OVERFLOW;
        }

        const auto composition = watermark::core::parse_native_preview_composition(
            std::string_view(reinterpret_cast<const char *>(request->composition_json_utf8),
                             input.composition_json_size),
            watermark::core::NativePixelSize{
                .width  = static_cast<std::int32_t>(source.pixels().width()),
                .height = static_cast<std::int32_t>(source.pixels().height()),
            });
        if (!composition.succeeded()) {
            diag::report_error("Native.Contract", format_parse_error(composition.error));
            return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
        }

        return render_decoded_source(source, *composition.composition, output);
    } catch (const std::bad_alloc &) {
        diag::report_error("Native.Preview", "Not enough memory to render preview frame from file.");
        return PREVIEW_FRAME_STATUS_ALLOCATION_FAILED;
    } catch (const std::overflow_error &exception) {
        diag::report_error("Native.Preview", exception.what());
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    } catch (const std::invalid_argument &exception) {
        diag::report_error("Native.Contract", exception.what());
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    } catch (const std::exception &exception) {
        diag::report_error("Native.Preview", exception.what());
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    } catch (...) {
        diag::report_error("Native.Preview",
                           "Unexpected native error during file preview rendering.");
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }
}

extern "C" int32_t create_preview_proxy(const NativePreviewProxyRequest *request,
                                        NativePreviewProxy              *output) noexcept
{
    diag::clear_last_error();
    if (request == nullptr || output == nullptr) {
        diag::report_error("Native.Proxy", "Preview proxy request or output pointer is null.");
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = {};

    PreviewProxyInput input{};
    if (validate_proxy_request(*request, &input) != PREVIEW_FRAME_STATUS_SUCCESS) {
        diag::report_error("Native.Contract", "Preview proxy request violates the C ABI contract.");
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    const auto debug_enabled = diag::is_enabled(diag::LogLevel::Debug);
    const auto started       = debug_enabled ? DiagnosticClock::now() : DiagnosticClock::time_point{};

    try {
        auto decoded = decode_source_file(input.source_image_format,
                                          input.source_path_size,
                                          request->source_path_utf8,
                                          input.target_long_edge);
        if (!decoded.succeeded()) {
            diag::report_error("Native.Decode", decoded.error().message);
            return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
        }

        auto proxy_source = prepare_proxy_source(
            std::move(decoded).take_value(), input.orientation, input.target_long_edge);
        const auto &proxy_pixels = proxy_source.pixels();
        if (proxy_pixels.width() == 0 || proxy_pixels.height() == 0
            || proxy_pixels.width() > std::numeric_limits<std::uint32_t>::max()
            || proxy_pixels.height() > std::numeric_limits<std::uint32_t>::max()) {
            diag::report_error("Native.Proxy",
                               "Prepared preview proxy dimensions are empty or overflow uint32.");
            return PREVIEW_FRAME_STATUS_OVERFLOW;
        }

        const auto proxy_width  = static_cast<std::uint32_t>(proxy_pixels.width());
        const auto proxy_height = static_cast<std::uint32_t>(proxy_pixels.height());

        auto owner = std::make_unique<PreviewProxyOwner>(
            std::move(proxy_source), input.source_image_format, input.color_configuration);
        *output = NativePreviewProxy{
            .width               = proxy_width,
            .height              = proxy_height,
            .source_image_format = request->source_image_format,
            .color_configuration = input.color_configuration,
            .proxy_handle        = owner.get(),
        };
        static_cast<void>(owner.release());
        if (debug_enabled) {
            diag::emit(diag::LogLevel::Debug,
                       "Native.Proxy",
                       "Preview proxy created: " + std::to_string(proxy_width) + "x"
                           + std::to_string(proxy_height)
                           + " (targetLongEdge=" + std::to_string(input.target_long_edge)
                           + ", elapsed=" + std::to_string(elapsed_microseconds(started)) + "us).");
        }
        return PREVIEW_FRAME_STATUS_SUCCESS;
    } catch (const std::bad_alloc &) {
        diag::report_error("Native.Proxy", "Not enough memory to create preview proxy.");
        return PREVIEW_FRAME_STATUS_ALLOCATION_FAILED;
    } catch (const std::overflow_error &exception) {
        diag::report_error("Native.Proxy", exception.what());
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    } catch (const std::invalid_argument &exception) {
        diag::report_error("Native.Contract", exception.what());
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    } catch (const std::exception &exception) {
        diag::report_error("Native.Proxy", exception.what());
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    } catch (...) {
        diag::report_error("Native.Proxy", "Unexpected native error while creating preview proxy.");
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }
}

static int32_t
create_proxy_frame(const NativePreviewProxyRenderRequest *request,
                   NativePreviewFrame                    *output,
                   NativePreviewLayerStatistics          *statistics,
                   NativePreviewDiagnostics              *diagnostics      = nullptr,
                   bool                                   use_layers       = false,
                   NativePreviewPhotoCompositeStatistics *photo_statistics = nullptr) noexcept
{
    if (request == nullptr || output == nullptr) {
        diag::report_error("Native.Preview",
                           "Proxy preview render request or output pointer is null.");
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = {};

    PreviewProxyRenderInput input{};
    if (validate_proxy_render_request(*request, &input) != PREVIEW_FRAME_STATUS_SUCCESS) {
        diag::report_error("Native.Contract",
                           "Proxy preview render request violates the C ABI contract.");
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    const auto debug_enabled = diag::is_enabled(diag::LogLevel::Debug);
    const auto debug_started =
        debug_enabled ? DiagnosticClock::now() : DiagnosticClock::time_point{};

    try {
        const auto &source = input.proxy_owner->source();
        if (source.pixels().width()
                > static_cast<std::size_t>(std::numeric_limits<std::int32_t>::max())
            || source.pixels().height()
                   > static_cast<std::size_t>(std::numeric_limits<std::int32_t>::max())) {
            diag::report_error("Native.Preview",
                               "Preview proxy source dimensions exceed int32 contract limits.");
            return PREVIEW_FRAME_STATUS_OVERFLOW;
        }

        const auto parse_started =
            diagnostics != nullptr ? DiagnosticClock::now() : DiagnosticClock::time_point{};
        const auto composition = watermark::core::parse_native_preview_composition(
            std::string_view(reinterpret_cast<const char *>(request->composition_json_utf8),
                             input.composition_json_size),
            watermark::core::NativePixelSize{
                .width  = static_cast<std::int32_t>(source.pixels().width()),
                .height = static_cast<std::int32_t>(source.pixels().height()),
            });
        if (diagnostics != nullptr) {
            diagnostics->composition_parse_microseconds = elapsed_microseconds(parse_started);
        }
        if (!composition.succeeded()) {
            diag::report_error("Native.Contract", format_parse_error(composition.error));
            return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
        }

        if (statistics == nullptr && diagnostics == nullptr) {
            const auto status = render_decoded_source(source, *composition.composition, output);
            if (status == PREVIEW_FRAME_STATUS_SUCCESS && debug_enabled) {
                diag::emit(diag::LogLevel::Debug,
                           "Native.Preview",
                           "Proxy frame rendered: " + std::to_string(output->width) + "x"
                               + std::to_string(output->height) + " (layered=0, elapsed="
                               + std::to_string(elapsed_microseconds(debug_started)) + "us).");
            }
            return status;
        }
        watermark::core::LayeredFrameStatistics  measured;
        watermark::core::RasterFrameRenderTiming timing;
        const auto                               raster_started =
            diagnostics != nullptr ? DiagnosticClock::now() : DiagnosticClock::time_point{};
        const auto rendered =
            statistics != nullptr || use_layers
                ? input.proxy_owner->layers().render(*composition.composition,
                                                     &measured,
                                                     diagnostics != nullptr ? &timing : nullptr)
                : watermark::core::RasterFrameRenderer().render(
                      source, *composition.composition, nullptr, &timing);
        if (diagnostics != nullptr) {
            diagnostics->raster_render_microseconds = elapsed_microseconds(raster_started);
            copy_raster_diagnostics(timing, *diagnostics);
            if (photo_statistics != nullptr) {
                copy_photo_diagnostics(timing.photo_composite, *photo_statistics);
            }
        }
        if (!rendered.succeeded()) {
            diag::report_error("Native.Render", rendered.error().message);
            return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
        }
        const auto layers = NativePreviewLayerStatistics{
            .base_render_microseconds    = measured.base_render_microseconds,
            .content_render_microseconds = measured.content_render_microseconds,
            .cached_pixel_bytes          = measured.cached_pixel_bytes,
            .cached_bases                = measured.cached_bases,
            .base_reused                 = measured.base_reused ? 1U : 0U,
        };
        if (statistics != nullptr) {
            *statistics = layers;
        }
        if (diagnostics != nullptr) {
            diagnostics->layers = layers;
        }
        const auto publish_status = publish_decoded_frame(rendered.value(), output, diagnostics);
        if (publish_status == PREVIEW_FRAME_STATUS_SUCCESS && debug_enabled) {
            diag::emit(diag::LogLevel::Debug,
                       "Native.Preview",
                       "Proxy frame rendered: " + std::to_string(output->width) + "x"
                           + std::to_string(output->height) + " (baseReused="
                           + std::to_string(layers.base_reused) + ", elapsed="
                           + std::to_string(elapsed_microseconds(debug_started)) + "us).");
        }
        return publish_status;
    } catch (const std::bad_alloc &) {
        diag::report_error("Native.Preview", "Not enough memory to render preview proxy frame.");
        return PREVIEW_FRAME_STATUS_ALLOCATION_FAILED;
    } catch (const std::overflow_error &exception) {
        diag::report_error("Native.Preview", exception.what());
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    } catch (const std::invalid_argument &exception) {
        diag::report_error("Native.Contract", exception.what());
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    } catch (const std::exception &exception) {
        diag::report_error("Native.Preview", exception.what());
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    } catch (...) {
        diag::report_error("Native.Preview",
                           "Unexpected native error while rendering preview proxy frame.");
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }
}

extern "C" int32_t create_preview_frame_from_proxy(const NativePreviewProxyRenderRequest *request,
                                                   NativePreviewFrame *output) noexcept
{
    diag::clear_last_error();
    return create_proxy_frame(request, output, nullptr);
}

extern "C" int32_t
create_raw_preview_frame_from_proxy(const NativePreviewProxyRawFrameRequest *request,
                                    NativePreviewFrame                      *output) noexcept
{
    diag::clear_last_error();
    if (request == nullptr || output == nullptr) {
        diag::report_error("Native.Preview",
                           "Raw proxy preview frame request or output pointer is null.");
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = {};

    if (request->proxy_handle == nullptr) {
        diag::report_error("Native.Contract",
                           "Raw proxy preview frame request requires a non-null proxy handle.");
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    try {
        const auto *proxy_owner = static_cast<const PreviewProxyOwner *>(request->proxy_handle);
        const auto &source      = proxy_owner->source();
        const auto &pixels      = source.pixels();
        const auto  source_long = std::max(pixels.width(), pixels.height());
        if (request->target_long_edge > 0U && request->target_long_edge < source_long) {
            const auto [target_width, target_height] =
                resolve_proxy_size(pixels, request->target_long_edge);
            if (target_width != pixels.width() || target_height != pixels.height()) {
                const auto resized = resize_source(source, target_width, target_height);
                return publish_decoded_frame(resized, output);
            }
        }
        return publish_decoded_frame(source, output);
    } catch (const std::bad_alloc &) {
        diag::report_error("Native.Preview",
                           "Not enough memory to create raw preview frame from proxy.");
        return PREVIEW_FRAME_STATUS_ALLOCATION_FAILED;
    } catch (const std::overflow_error &exception) {
        diag::report_error("Native.Preview", exception.what());
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    } catch (const std::invalid_argument &exception) {
        diag::report_error("Native.Contract", exception.what());
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    } catch (const std::exception &exception) {
        diag::report_error("Native.Preview", exception.what());
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    } catch (...) {
        diag::report_error("Native.Preview",
                           "Unexpected native error while creating raw preview frame from proxy.");
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }
}

extern "C" int32_t
create_layered_preview_frame_from_proxy(const NativePreviewProxyRenderRequest *request,
                                        NativePreviewFrame                    *output,
                                        NativePreviewLayerStatistics          *statistics) noexcept
{
    static_assert(sizeof(NativePreviewLayerStatistics) == 32);
    static_assert(offsetof(NativePreviewLayerStatistics, base_reused) == 28);
    diag::clear_last_error();
    if (statistics == nullptr) {
        if (output != nullptr) {
            *output = {};
        }
        diag::report_error("Native.Preview",
                           "Layered preview frame statistics output pointer is null.");
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }
    *statistics = {};
    return create_proxy_frame(request, output, statistics);
}

extern "C" int32_t
create_diagnostic_preview_frame_from_proxy(const NativePreviewProxyRenderRequest *request,
                                           uint32_t                               use_layers,
                                           NativePreviewFrame                    *output,
                                           NativePreviewDiagnostics              *statistics,
                                           uint32_t statistics_size) noexcept
{
    static_assert(sizeof(NativePreviewDiagnostics) == 280);
    static_assert(offsetof(NativePreviewDiagnostics, layers) == 8);
    static_assert(offsetof(NativePreviewDiagnostics, total_microseconds) == 40);
    static_assert(offsetof(NativePreviewDiagnostics, frame_publish_microseconds) == 272);
    diag::clear_last_error();
    if (output != nullptr) {
        *output = {};
    }
    // Never dereference an undersized statistics buffer, including its header.
    if (statistics == nullptr || statistics_size < sizeof(NativePreviewDiagnostics)
        || use_layers > 1U) {
        diag::report_error("Native.Preview",
                           "Diagnostic V1 preview frame arguments or buffer size are invalid.");
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }
    *statistics             = {};
    statistics->struct_size = static_cast<uint32_t>(sizeof(NativePreviewDiagnostics));
    statistics->version     = 1U;
    const auto started      = DiagnosticClock::now();
    const auto result = create_proxy_frame(request, output, nullptr, statistics, use_layers == 1U);
    statistics->total_microseconds = elapsed_microseconds(started);
    return result;
}

extern "C" int32_t
create_diagnostic_preview_frame_v2_from_proxy(const NativePreviewProxyRenderRequest *request,
                                              uint32_t                               use_layers,
                                              NativePreviewFrame                    *output,
                                              NativePreviewDiagnosticsV2            *statistics,
                                              uint32_t statistics_size) noexcept
{
    static_assert(sizeof(NativePreviewDiagnosticsV2) == 368);
    static_assert(offsetof(NativePreviewDiagnosticsV2, photo_composite) == 280);
    static_assert(offsetof(NativePreviewPhotoCompositeStatistics, mixed_rows) == 80);
    diag::clear_last_error();
    if (output != nullptr) {
        *output = {};
    }
    if (statistics == nullptr || statistics_size < sizeof(NativePreviewDiagnosticsV2)
        || use_layers > 1U) {
        diag::report_error("Native.Preview",
                           "Diagnostic V2 preview frame arguments or buffer size are invalid.");
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }
    *statistics                     = {};
    statistics->preview.struct_size = static_cast<uint32_t>(sizeof(NativePreviewDiagnosticsV2));
    statistics->preview.version     = 2;
    const auto started              = DiagnosticClock::now();
    const auto status               = create_proxy_frame(request,
                                           output,
                                           nullptr,
                                           &statistics->preview,
                                           use_layers != 0,
                                           &statistics->photo_composite);
    statistics->preview.total_microseconds = elapsed_microseconds(started);
    return status;
}

extern "C" int32_t validate_preview_frame(const NativePreviewFrame *frame) noexcept
{
    if (frame == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    return validate(*frame);
}

extern "C" int32_t get_native_preview_frame_abi_layout(NativePreviewFrameAbiLayout *output) noexcept
{
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewFrameAbiLayout{
        .struct_size   = static_cast<std::uint32_t>(sizeof(NativePreviewFrame)),
        .width_offset  = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, width)),
        .height_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, height)),
        .pixel_format_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewFrame, pixel_format)),
        .alpha_mode_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, alpha_mode)),
        .row_stride_offset = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, row_stride)),
        .data_offset       = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, data)),
        .data_size_offset  = static_cast<std::uint32_t>(offsetof(NativePreviewFrame, data_size)),
        .frame_handle_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewFrame, frame_handle)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t
get_native_preview_render_request_abi_layout(NativePreviewRenderRequestAbiLayout *output) noexcept
{
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewRenderRequestAbiLayout{
        .struct_size   = static_cast<std::uint32_t>(sizeof(NativePreviewRenderRequest)),
        .width_offset  = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, width)),
        .height_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, height)),
        .pixel_format_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, pixel_format)),
        .source_image_format_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, source_image_format)),
        .row_stride_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, row_stride)),
        .data_offset = static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, data)),
        .data_size_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, data_size)),
        .icc_profile_data_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, icc_profile_data)),
        .icc_profile_size_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, icc_profile_size)),
        .composition_json_utf8_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, composition_json_utf8)),
        .composition_json_size_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewRenderRequest, composition_json_size)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t get_native_preview_file_render_request_abi_layout(
    NativePreviewFileRenderRequestAbiLayout *output) noexcept
{
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewFileRenderRequestAbiLayout{
        .struct_size = static_cast<std::uint32_t>(sizeof(NativePreviewFileRenderRequest)),
        .source_image_format_offset = static_cast<std::uint32_t>(
            offsetof(NativePreviewFileRenderRequest, source_image_format)),
        .source_path_utf8_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewFileRenderRequest, source_path_utf8)),
        .source_path_size_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewFileRenderRequest, source_path_size)),
        .composition_json_utf8_offset = static_cast<std::uint32_t>(
            offsetof(NativePreviewFileRenderRequest, composition_json_utf8)),
        .composition_json_size_offset = static_cast<std::uint32_t>(
            offsetof(NativePreviewFileRenderRequest, composition_json_size)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t
get_native_preview_proxy_request_abi_layout(NativePreviewProxyRequestAbiLayout *output) noexcept
{
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewProxyRequestAbiLayout{
        .struct_size = static_cast<std::uint32_t>(sizeof(NativePreviewProxyRequest)),
        .source_image_format_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewProxyRequest, source_image_format)),
        .orientation_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewProxyRequest, orientation)),
        .color_configuration_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewProxyRequest, color_configuration)),
        .target_long_edge_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewProxyRequest, target_long_edge)),
        .source_path_utf8_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewProxyRequest, source_path_utf8)),
        .source_path_size_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewProxyRequest, source_path_size)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t get_native_preview_proxy_abi_layout(NativePreviewProxyAbiLayout *output) noexcept
{
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewProxyAbiLayout{
        .struct_size   = static_cast<std::uint32_t>(sizeof(NativePreviewProxy)),
        .width_offset  = static_cast<std::uint32_t>(offsetof(NativePreviewProxy, width)),
        .height_offset = static_cast<std::uint32_t>(offsetof(NativePreviewProxy, height)),
        .source_image_format_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewProxy, source_image_format)),
        .color_configuration_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewProxy, color_configuration)),
        .proxy_handle_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewProxy, proxy_handle)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t get_native_preview_proxy_render_request_abi_layout(
    NativePreviewProxyRenderRequestAbiLayout *output) noexcept
{
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewProxyRenderRequestAbiLayout{
        .struct_size = static_cast<std::uint32_t>(sizeof(NativePreviewProxyRenderRequest)),
        .proxy_handle_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewProxyRenderRequest, proxy_handle)),
        .composition_json_utf8_offset = static_cast<std::uint32_t>(
            offsetof(NativePreviewProxyRenderRequest, composition_json_utf8)),
        .composition_json_size_offset = static_cast<std::uint32_t>(
            offsetof(NativePreviewProxyRenderRequest, composition_json_size)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t get_native_preview_proxy_raw_frame_request_abi_layout(
    NativePreviewProxyRawFrameRequestAbiLayout *output) noexcept
{
    if (output == nullptr) {
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }

    *output = NativePreviewProxyRawFrameRequestAbiLayout{
        .struct_size = static_cast<std::uint32_t>(sizeof(NativePreviewProxyRawFrameRequest)),
        .proxy_handle_offset =
            static_cast<std::uint32_t>(offsetof(NativePreviewProxyRawFrameRequest, proxy_handle)),
        .target_long_edge_offset = static_cast<std::uint32_t>(
            offsetof(NativePreviewProxyRawFrameRequest, target_long_edge)),
    };
    return PREVIEW_FRAME_STATUS_SUCCESS;
}

extern "C" int32_t export_rendered_file(const NativeExportFileRequest *request) noexcept
{
    diag::clear_last_error();
    if (request == nullptr) {
        diag::report_error("Native.Export", "Native export request pointer is null.");
        return NATIVE_EXPORT_FILE_STATUS_INVALID_ARGUMENT;
    }
    if (!is_valid_orientation(request->orientation) || request->render_request_json_utf8 == nullptr
        || request->render_request_json_size == 0
        || !fits_size_t(request->render_request_json_size)) {
        diag::report_error("Native.Contract",
                           "Native export request envelope violates the C ABI contract.");
        return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
    }

    const auto debug_enabled = diag::is_enabled(diag::LogLevel::Debug);
    const auto export_started =
        debug_enabled ? DiagnosticClock::now() : DiagnosticClock::time_point{};

    try {
        const auto parsed = watermark::core::parse_native_render_request(
            std::string_view(reinterpret_cast<const char *>(request->render_request_json_utf8),
                             static_cast<std::size_t>(request->render_request_json_size)));
        if (!parsed.succeeded()) {
            diag::report_error("Native.Contract", format_parse_error(parsed.error));
            return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
        }

        const auto &render_request = *parsed.request;
        const auto &input_path     = render_request.input.path;
        const auto  decode_started =
            debug_enabled ? DiagnosticClock::now() : DiagnosticClock::time_point{};
        auto decoded =
            decode_source_file(render_request.input.format,
                               input_path.size(),
                               reinterpret_cast<const std::uint8_t *>(input_path.data()));
        if (!decoded.succeeded()) {
            diag::report_error("Native.Decode", decoded.error().message);
            return NATIVE_EXPORT_FILE_STATUS_INPUT_FAILED;
        }
        const auto decode_us = debug_enabled ? elapsed_microseconds(decode_started) : 0U;

        auto       source = orient_source(std::move(decoded).take_value(), request->orientation);
        const auto expected_format = render_request.input.format;
        if (source.source_format() != expected_format
            || source.pixels().width()
                   != static_cast<std::size_t>(render_request.input.pixel_size.width)
            || source.pixels().height()
                   != static_cast<std::size_t>(render_request.input.pixel_size.height)) {
            diag::report_error(
                "Native.Contract",
                "Decoded source dimensions (" + std::to_string(source.pixels().width()) + "x"
                    + std::to_string(source.pixels().height())
                    + ") do not match contract input.pixelSize ("
                    + std::to_string(render_request.input.pixel_size.width) + "x"
                    + std::to_string(render_request.input.pixel_size.height) + ").");
            return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
        }

        const auto render_started =
            debug_enabled ? DiagnosticClock::now() : DiagnosticClock::time_point{};
        const watermark::core::RasterFrameRenderer renderer;
        const auto rendered = renderer.render(source, render_request.composition);
        if (!rendered.succeeded()) {
            diag::report_error("Native.Render", rendered.error().message);
            return NATIVE_EXPORT_FILE_STATUS_RENDER_FAILED;
        }
        const auto render_us = debug_enabled ? elapsed_microseconds(render_started) : 0U;

        const auto encode_started =
            debug_enabled ? DiagnosticClock::now() : DiagnosticClock::time_point{};
        std::size_t encoded_bytes = 0U;
        const auto  export_status =
            encode_and_write_output(rendered.value(), render_request.output, &encoded_bytes);
        if (export_status == NATIVE_EXPORT_FILE_STATUS_SUCCESS && debug_enabled) {
            const auto encode_us = elapsed_microseconds(encode_started);
            const auto total_us  = elapsed_microseconds(export_started);
            diag::emit(diag::LogLevel::Debug,
                       "Native.Export",
                       "Export completed: " + std::to_string(rendered.value().pixels().width())
                           + "x" + std::to_string(rendered.value().pixels().height()) + ", bytes="
                           + std::to_string(encoded_bytes) + " (decode=" + std::to_string(decode_us)
                           + "us, render=" + std::to_string(render_us)
                           + "us, encodeWrite=" + std::to_string(encode_us)
                           + "us, total=" + std::to_string(total_us) + "us).");
        }
        return export_status;
    } catch (const std::bad_alloc &) {
        diag::report_error("Native.Export", "Not enough memory to export rendered image.");
        return NATIVE_EXPORT_FILE_STATUS_ALLOCATION_FAILED;
    } catch (const std::overflow_error &exception) {
        diag::report_error("Native.Export", exception.what());
        return NATIVE_EXPORT_FILE_STATUS_OVERFLOW;
    } catch (const std::invalid_argument &exception) {
        diag::report_error("Native.Contract", exception.what());
        return NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT;
    } catch (const std::exception &exception) {
        diag::report_error("Native.Export", exception.what());
        return NATIVE_EXPORT_FILE_STATUS_INTERNAL_ERROR;
    } catch (...) {
        diag::report_error("Native.Export", "Unexpected native error during image export.");
        return NATIVE_EXPORT_FILE_STATUS_INTERNAL_ERROR;
    }
}

extern "C" int32_t
get_native_export_file_request_abi_layout(NativeExportFileRequestAbiLayout *output) noexcept
{
    if (output == nullptr) {
        return NATIVE_EXPORT_FILE_STATUS_INVALID_ARGUMENT;
    }

    *output = NativeExportFileRequestAbiLayout{
        .struct_size = static_cast<std::uint32_t>(sizeof(NativeExportFileRequest)),
        .orientation_offset =
            static_cast<std::uint32_t>(offsetof(NativeExportFileRequest, orientation)),
        .render_request_json_utf8_offset =
            static_cast<std::uint32_t>(offsetof(NativeExportFileRequest, render_request_json_utf8)),
        .render_request_json_size_offset =
            static_cast<std::uint32_t>(offsetof(NativeExportFileRequest, render_request_json_size)),
    };
    return NATIVE_EXPORT_FILE_STATUS_SUCCESS;
}

extern "C" void release_preview_frame(FrameHandle frame_handle) noexcept
{
    delete static_cast<PreviewFrameOwner *>(frame_handle);
}

extern "C" void release_preview_proxy(PreviewProxyHandle proxy_handle) noexcept
{
    delete static_cast<PreviewProxyOwner *>(proxy_handle);
}
