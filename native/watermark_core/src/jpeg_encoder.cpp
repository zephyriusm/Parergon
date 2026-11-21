#include "watermark_core/jpeg_encoder.h"

#include <array>
#include <cstddef>
#include <exception>
#include <limits>
#include <memory>
#include <new>
#include <string>
#include <utility>
#include <vector>

#include "jpeg_encode_bridge.h"
#include "watermark_core/color_management.h"

namespace watermark::core {

namespace {

class JpegEncodedBufferDeleter {
public:
    void operator()(unsigned char *data) const noexcept
    {
        watermark_jpeg_encoded_buffer_free(data);
    }
};

using JpegEncodedBufferPointer = std::unique_ptr<unsigned char, JpegEncodedBufferDeleter>;

[[nodiscard]] ImageErrorCode to_image_error_code(WatermarkJpegEncodeStatus status) noexcept
{
    switch (status) {
        case WATERMARK_JPEG_ENCODE_STATUS_INVALID_INPUT:
            return ImageErrorCode::InvalidInput;
        case WATERMARK_JPEG_ENCODE_STATUS_UNSUPPORTED_PIXEL_FORMAT:
            return ImageErrorCode::UnsupportedPixelFormat;
        case WATERMARK_JPEG_ENCODE_STATUS_ENCODE_FAILED:
        case WATERMARK_JPEG_ENCODE_STATUS_SUCCESS:
        default:
            return ImageErrorCode::EncodeFailed;
    }
}

[[nodiscard]] std::string
make_encoder_message(const std::array<char, WATERMARK_JPEG_ENCODE_ERROR_MESSAGE_CAPACITY> &message)
{
    if (message.front() == '\0') {
        return "JPEG encoder failed.";
    }

    return message.data();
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

} // namespace

ImageFormat JpegEncoder::format() const noexcept
{
    return ImageFormat::Jpeg;
}

ImageResult<EncodedImage> JpegEncoder::encode(const DecodedImage      &image,
                                              const JpegEncodeOptions &options) const
{
    if (options.quality < 0 || options.quality > 100) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "JPEG quality must be between 0 and 100.");
    }

    const auto &pixels = image.pixels();
    if (pixels.is_empty() || pixels.width() == 0 || pixels.height() == 0) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "JPEG input pixels and dimensions must be available.");
    }

    if (pixels.format() != PixelFormat::Rgb8) {
        return make_failure(
            ImageErrorCode::UnsupportedPixelFormat,
            "JPEG encoding supports RGB8 pixels only; alpha must be composited before encoding.");
    }

    if (!has_valid_pixel_storage(pixels)) {
        return make_failure(ImageErrorCode::InvalidInput,
                            "JPEG input pixel storage is not large enough for its row layout.");
    }

    const auto color_profile = resolve_image_color_profile(image);
    if (!color_profile.succeeded()) {
        return make_failure(color_profile.error().code, color_profile.error().message);
    }

    try {
        std::array<char, WATERMARK_JPEG_ENCODE_ERROR_MESSAGE_CAPACITY> error_message{};
        unsigned char                                                 *raw_output  = nullptr;
        std::size_t                                                    output_size = 0;
        const auto status = watermark_jpeg_encode_rgb8(
            reinterpret_cast<const unsigned char *>(pixels.row(0).data()),
            pixels.width(),
            pixels.height(),
            pixels.row_stride(),
            options.quality,
            reinterpret_cast<const unsigned char *>(color_profile.value().icc_data().data()),
            color_profile.value().icc_data().size(),
            &raw_output,
            &output_size,
            error_message.data(),
            error_message.size());
        if (status != WATERMARK_JPEG_ENCODE_STATUS_SUCCESS) {
            return make_failure(to_image_error_code(status), make_encoder_message(error_message));
        }

        JpegEncodedBufferPointer output(raw_output);
        EncodedImage             encoded{
                        .format = ImageFormat::Jpeg,
                        .data = std::vector<std::byte>(reinterpret_cast<const std::byte *>(output.get()),
                                           reinterpret_cast<const std::byte *>(output.get())
                                               + output_size),
        };
        return ImageResult<EncodedImage>::success(std::move(encoded));
    } catch (const std::bad_alloc &) {
        return make_failure(ImageErrorCode::EncodeFailed,
                            "Not enough memory to store encoded JPEG bytes.");
    } catch (const std::exception &exception) {
        return make_failure(ImageErrorCode::EncodeFailed,
                            std::string("JPEG encoding failed: ") + exception.what());
    }
}

} // namespace watermark::core
