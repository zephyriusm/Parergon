#include "watermark_core/png_encoder.h"

#include <algorithm>
#include <array>
#include <chrono>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <exception>
#include <limits>
#include <memory>
#include <new>
#include <optional>
#include <string>
#include <utility>
#include <vector>

#include "pixel_sample_operations.h"
#include "png_encode_bridge.h"
#include "watermark_core/color_management.h"

namespace watermark::core {

namespace {

using detail::load_u16;
using detail::reduce_to_u8;

class PngEncodedBufferDeleter {
public:
    void operator()(unsigned char *data) const noexcept
    {
        watermark_png_encoded_buffer_free(data);
    }
};

using PngEncodedBufferPointer = std::unique_ptr<unsigned char, PngEncodedBufferDeleter>;

[[nodiscard]] ImageErrorCode to_image_error_code(WatermarkPngEncodeStatus status) noexcept
{
    switch (status) {
        case WATERMARK_PNG_ENCODE_STATUS_INVALID_INPUT:
            return ImageErrorCode::InvalidInput;
        case WATERMARK_PNG_ENCODE_STATUS_UNSUPPORTED_PIXEL_FORMAT:
            return ImageErrorCode::UnsupportedPixelFormat;
        case WATERMARK_PNG_ENCODE_STATUS_ENCODE_FAILED:
        case WATERMARK_PNG_ENCODE_STATUS_SUCCESS:
        default:
            return ImageErrorCode::EncodeFailed;
    }
}

[[nodiscard]] std::string
make_encoder_message(const std::array<char, WATERMARK_PNG_ENCODE_ERROR_MESSAGE_CAPACITY> &message)
{
    if (message.front() == '\0') {
        return "PNG encoder failed.";
    }

    return message.data();
}

[[nodiscard]] std::optional<WatermarkPngEncodePixelFormat>
to_bridge_pixel_format(PixelFormat format) noexcept
{
    switch (format) {
        case PixelFormat::Rgb8:
            return WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGB8;
        case PixelFormat::Rgba8:
            return WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGBA8;
        case PixelFormat::Rgb16:
            return WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGB16;
        case PixelFormat::Rgba16:
            return WATERMARK_PNG_ENCODE_PIXEL_FORMAT_RGBA16;
        default:
            return std::nullopt;
    }
}

[[nodiscard]] std::optional<WatermarkPngEncodeFilterStrategy>
to_bridge_filter_strategy(PngFilterStrategy strategy) noexcept
{
    switch (strategy) {
        case PngFilterStrategy::Default:
            return WATERMARK_PNG_ENCODE_FILTER_DEFAULT;
        case PngFilterStrategy::None:
            return WATERMARK_PNG_ENCODE_FILTER_NONE;
        case PngFilterStrategy::Sub:
            return WATERMARK_PNG_ENCODE_FILTER_SUB;
        case PngFilterStrategy::Up:
            return WATERMARK_PNG_ENCODE_FILTER_UP;
        case PngFilterStrategy::Average:
            return WATERMARK_PNG_ENCODE_FILTER_AVERAGE;
        case PngFilterStrategy::Paeth:
            return WATERMARK_PNG_ENCODE_FILTER_PAETH;
        default:
            return std::nullopt;
    }
}

[[nodiscard]] ImageResult<EncodedImage> make_failure(ImageErrorCode code, std::string message)
{
    return ImageResult<EncodedImage>::failure(ImageError{
        .code    = code,
        .message = std::move(message),
    });
}

[[nodiscard]] bool has_valid_pixel_storage(const PixelBuffer &pixels) noexcept
{
    const auto format_info = pixels.format_info();
    if (format_info.bytes_per_pixel == 0 || pixels.width() == 0 || pixels.height() == 0) {
        return false;
    }

    const auto bytes_per_pixel = static_cast<std::size_t>(format_info.bytes_per_pixel);
    if (pixels.width() > std::numeric_limits<std::size_t>::max() / bytes_per_pixel) {
        return false;
    }

    const auto minimum_row_stride = pixels.width() * bytes_per_pixel;
    if (pixels.row_stride() < minimum_row_stride || pixels.row_stride() == 0) {
        return false;
    }

    if (pixels.height() > std::numeric_limits<std::size_t>::max() / pixels.row_stride()) {
        return false;
    }

    return pixels.size_bytes() >= pixels.row_stride() * pixels.height();
}

[[nodiscard]] ImageResult<DecodedImage> make_quantization_failure(ImageErrorCode code,
                                                                  std::string    message)
{
    return ImageResult<DecodedImage>::failure(ImageError{
        .code    = code,
        .message = std::move(message),
    });
}

[[nodiscard]] std::uint8_t quantize_16bit_channel(
    std::uint16_t sample, std::size_t x, std::size_t y, std::size_t channel, bool dither) noexcept
{
    if (!dither) {
        return reduce_to_u8(sample);
    }

    constexpr std::array<std::array<std::uint8_t, 8>, 8> bayer_matrix{
        std::array<std::uint8_t, 8>{0, 48, 12, 60, 3, 51, 15, 63},
        std::array<std::uint8_t, 8>{32, 16, 44, 28, 35, 19, 47, 31},
        std::array<std::uint8_t, 8>{8, 56, 4, 52, 11, 59, 7, 55},
        std::array<std::uint8_t, 8>{40, 24, 36, 20, 43, 27, 39, 23},
        std::array<std::uint8_t, 8>{2, 50, 14, 62, 1, 49, 13, 61},
        std::array<std::uint8_t, 8>{34, 18, 46, 30, 33, 17, 45, 29},
        std::array<std::uint8_t, 8>{10, 58, 6, 54, 9, 57, 5, 53},
        std::array<std::uint8_t, 8>{42, 26, 38, 22, 41, 25, 37, 21},
    };

    const auto base      = static_cast<std::uint32_t>(sample) / 257U;
    const auto remainder = static_cast<std::uint32_t>(sample) % 257U;
    const auto threshold =
        static_cast<std::uint32_t>(bayer_matrix[(y + (channel * 3U)) % bayer_matrix.size()]
                                               [(x + (channel * 5U)) % bayer_matrix.front().size()])
            * 4U
        + 2U;
    return static_cast<std::uint8_t>(std::min(255U, base + (remainder > threshold ? 1U : 0U)));
}

[[nodiscard]] ImageResult<DecodedImage> quantize_to_8bit(const DecodedImage &image, bool dither)
{
    const auto &source_pixels = image.pixels();
    const auto  source_format = source_pixels.format();
    const auto  target_format = source_format == PixelFormat::Rgb16    ? PixelFormat::Rgb8
                                : source_format == PixelFormat::Rgba16 ? PixelFormat::Rgba8
                                                                       : PixelFormat::Rgb8;
    const auto  source_info   = source_pixels.format_info();
    if ((source_format != PixelFormat::Rgb16 && source_format != PixelFormat::Rgba16)
        || source_info.channel_count == 0 || source_info.bytes_per_pixel == 0) {
        return make_quantization_failure(
            ImageErrorCode::UnsupportedPixelFormat,
            "PNG eight-bit output requires RGB16 or RGBA16 source pixels.");
    }

    try {
        PixelBuffer target_pixels(source_pixels.width(), source_pixels.height(), target_format);
        const auto  target_info = target_pixels.format_info();
        for (std::size_t y = 0; y < source_pixels.height(); ++y) {
            const auto source_row = source_pixels.row(y);
            auto       target_row = target_pixels.row(y);
            for (std::size_t x = 0; x < source_pixels.width(); ++x) {
                const auto source_offset =
                    x * static_cast<std::size_t>(source_info.bytes_per_pixel);
                const auto target_offset =
                    x * static_cast<std::size_t>(target_info.bytes_per_pixel);
                for (std::size_t channel = 0; channel < source_info.channel_count; ++channel) {
                    const auto sample =
                        load_u16(source_row.data() + source_offset + (channel * 2U));
                    target_row[target_offset + channel] = std::byte{
                        quantize_16bit_channel(sample, x, y, channel, dither),
                    };
                }
            }
        }

        return ImageResult<DecodedImage>::success(
            DecodedImage(std::move(target_pixels), image.source_format(), image.color_profile()));
    } catch (const std::bad_alloc &) {
        return make_quantization_failure(ImageErrorCode::EncodeFailed,
                                         "Not enough memory to quantize PNG output to eight bits.");
    } catch (const std::exception &exception) {
        return make_quantization_failure(ImageErrorCode::EncodeFailed,
                                         std::string("PNG eight-bit quantization failed: ")
                                             + exception.what());
    }
}

} // namespace

ImageFormat PngEncoder::format() const noexcept
{
    return ImageFormat::Png;
}

ImageResult<PngPreparedImage> PngEncoder::prepare_for_encoding(const DecodedImage &image,
                                                               PngOutputBitDepth   output_bit_depth,
                                                               bool dither_16bit_to_8bit,
                                                               PngEncodeTiming *timing) const
{
    if (timing != nullptr) {
        *timing = {};
    }

    if (output_bit_depth != PngOutputBitDepth::PreserveSource
        && output_bit_depth != PngOutputBitDepth::Eight) {
        return ImageResult<PngPreparedImage>::failure(ImageError{
            .code    = ImageErrorCode::InvalidInput,
            .message = "PNG output bit depth is not supported.",
        });
    }

    const auto &source_pixels = image.pixels();
    if (source_pixels.is_empty() || source_pixels.width() == 0 || source_pixels.height() == 0) {
        return ImageResult<PngPreparedImage>::failure(ImageError{
            .code    = ImageErrorCode::InvalidInput,
            .message = "PNG input pixels and dimensions must be available.",
        });
    }

    if (!has_valid_pixel_storage(source_pixels)) {
        return ImageResult<PngPreparedImage>::failure(ImageError{
            .code    = ImageErrorCode::InvalidInput,
            .message = "PNG input pixel storage is not large enough for its row layout.",
        });
    }

    if (output_bit_depth != PngOutputBitDepth::Eight
        || source_pixels.format_info().bits_per_channel != 16) {
        return ImageResult<PngPreparedImage>::success(PngPreparedImage(image));
    }

    const auto quantization_started = std::chrono::steady_clock::now();
    auto       quantized            = quantize_to_8bit(image, dither_16bit_to_8bit);
    if (timing != nullptr) {
        timing->quantization_microseconds =
            static_cast<std::uint64_t>(std::chrono::duration_cast<std::chrono::microseconds>(
                                           std::chrono::steady_clock::now() - quantization_started)
                                           .count());
    }
    if (!quantized.succeeded()) {
        return ImageResult<PngPreparedImage>::failure(quantized.error());
    }

    return ImageResult<PngPreparedImage>::success(
        PngPreparedImage(std::move(quantized).take_value()));
}

ImageResult<EncodedImage> PngEncoder::encode_prepared(const PngPreparedImage &prepared_image,
                                                      int                     compression_level,
                                                      PngFilterStrategy       filter_strategy,
                                                      PngEncodeTiming        *timing) const
{
    if (timing != nullptr) {
        *timing = {};
    }

    if (compression_level < 0 || compression_level > 9) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "PNG compression level must be between 0 and 9.");
    }

    const auto bridge_filter_strategy = to_bridge_filter_strategy(filter_strategy);
    if (!bridge_filter_strategy.has_value()) {
        return make_failure(ImageErrorCode::InvalidInput, "PNG filter strategy is not supported.");
    }

    const auto &image  = prepared_image.image();
    const auto &pixels = image.pixels();
    if (pixels.is_empty() || pixels.width() == 0 || pixels.height() == 0) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "PNG input pixels and dimensions must be available.");
    }

    if (!has_valid_pixel_storage(pixels)) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "PNG input pixel storage is not large enough for its row layout.");
    }

    const auto pixel_format = to_bridge_pixel_format(pixels.format());
    if (!pixel_format.has_value()) {
        return make_failure(ImageErrorCode::UnsupportedPixelFormat,
                            "PNG pixel format is not supported by this encoder.");
    }

    const auto color_profile = resolve_image_color_profile(image);
    if (!color_profile.succeeded()) {
        return make_failure(color_profile.error().code, color_profile.error().message);
    }

    try {
        std::array<char, WATERMARK_PNG_ENCODE_ERROR_MESSAGE_CAPACITY> error_message{};
        unsigned char                                                *raw_output  = nullptr;
        std::size_t                                                   output_size = 0;
        const auto encoding_started = std::chrono::steady_clock::now();
        const auto status           = watermark_png_encode(
            reinterpret_cast<const unsigned char *>(pixels.row(0).data()),
            pixels.width(),
            pixels.height(),
            pixels.row_stride(),
            *pixel_format,
            compression_level,
            *bridge_filter_strategy,
            reinterpret_cast<const unsigned char *>(color_profile.value().icc_data().data()),
            color_profile.value().icc_data().size(),
            &raw_output,
            &output_size,
            error_message.data(),
            error_message.size());
        if (timing != nullptr) {
            timing->encoding_microseconds =
                static_cast<std::uint64_t>(std::chrono::duration_cast<std::chrono::microseconds>(
                                               std::chrono::steady_clock::now() - encoding_started)
                                               .count());
        }
        if (status != WATERMARK_PNG_ENCODE_STATUS_SUCCESS) {
            return make_failure(to_image_error_code(status), make_encoder_message(error_message));
        }

        PngEncodedBufferPointer output(raw_output);
        EncodedImage            encoded{
                       .format = ImageFormat::Png,
                       .data = std::vector<std::byte>(reinterpret_cast<const std::byte *>(output.get()),
                                           reinterpret_cast<const std::byte *>(output.get())
                                               + output_size),
        };
        return ImageResult<EncodedImage>::success(std::move(encoded));
    } catch (const std::bad_alloc &) {
        return make_failure(ImageErrorCode::EncodeFailed,
                            "Not enough memory to store encoded PNG bytes.");
    } catch (const std::exception &exception) {
        return make_failure(ImageErrorCode::EncodeFailed,
                            std::string("PNG encoding failed: ") + exception.what());
    }
}

ImageResult<EncodedImage> PngEncoder::encode(const DecodedImage     &image,
                                             const PngEncodeOptions &options,
                                             PngEncodeTiming        *timing) const
{
    if (timing != nullptr) {
        *timing = {};
    }

    PngEncodeTiming preparation_timing;
    const auto      prepared = prepare_for_encoding(
        image, options.output_bit_depth, options.dither_16bit_to_8bit, &preparation_timing);
    if (!prepared.succeeded()) {
        return make_failure(prepared.error().code, prepared.error().message);
    }

    PngEncodeTiming encoding_timing;
    const auto      encoded = encode_prepared(
        prepared.value(), options.compression_level, options.filter_strategy, &encoding_timing);
    if (timing != nullptr) {
        timing->quantization_microseconds = preparation_timing.quantization_microseconds;
        timing->encoding_microseconds     = encoding_timing.encoding_microseconds;
    }
    return encoded;
}

} // namespace watermark::core
