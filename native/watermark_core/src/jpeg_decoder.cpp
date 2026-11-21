#include "watermark_core/jpeg_decoder.h"

#include <array>
#include <cstdio>
#include <cstring>
#include <exception>
#include <memory>
#include <new>
#include <optional>
#include <stdexcept>
#include <string>
#include <utility>

#include "jpeg_decode_bridge.h"
#include "watermark_core/color_management.h"

namespace watermark::core {

namespace {

class JpegDecoderStateDeleter {
public:
    void operator()(WatermarkJpegDecoderState *state) const noexcept
    {
        watermark_jpeg_decoder_destroy(state);
    }
};

using JpegDecoderStatePointer = std::unique_ptr<WatermarkJpegDecoderState, JpegDecoderStateDeleter>;
using InputFilePointer        = std::unique_ptr<std::FILE, decltype(&std::fclose)>;

[[nodiscard]] std::FILE *open_binary_read_file(const std::filesystem::path &path) noexcept
{
#if defined(_WIN32)
    std::FILE *input = nullptr;
    if (_wfopen_s(&input, path.c_str(), L"rb") != 0) {
        return nullptr;
    }

    return input;
#else
    return std::fopen(path.c_str(), "rb");
#endif
}

[[nodiscard]] ImageErrorCode to_image_error_code(WatermarkJpegDecodeStatus status) noexcept
{
    switch (status) {
        case WATERMARK_JPEG_DECODE_STATUS_INVALID_IMAGE:
            return ImageErrorCode::InvalidImageData;
        case WATERMARK_JPEG_DECODE_STATUS_UNSUPPORTED_PIXEL_FORMAT:
            return ImageErrorCode::UnsupportedPixelFormat;
        case WATERMARK_JPEG_DECODE_STATUS_DECODE_FAILED:
        case WATERMARK_JPEG_DECODE_STATUS_SUCCESS:
        default:
            return ImageErrorCode::DecodeFailed;
    }
}

[[nodiscard]] std::string
make_decoder_message(const std::array<char, WATERMARK_JPEG_ERROR_MESSAGE_CAPACITY> &message)
{
    if (message.front() == '\0') {
        return "JPEG decoder failed.";
    }

    return message.data();
}

[[nodiscard]] ImageResult<std::optional<ColorProfile>>
resolve_color_profile(const WatermarkJpegDecoderState *state)
{
    const auto *icc_data = watermark_jpeg_decoder_icc_data(state);
    const auto  icc_size = watermark_jpeg_decoder_icc_size(state);
    if (icc_data == nullptr || icc_size == 0) {
        return ImageResult<std::optional<ColorProfile>>::success(std::nullopt);
    }

    ColorProfile color_profile;
    color_profile.icc_data.resize(icc_size);
    std::memcpy(color_profile.icc_data.data(), icc_data, icc_size);
    const auto validated_profile = RgbColorProfile::from_icc_bytes(color_profile.icc_data);
    if (!validated_profile.succeeded()) {
        return ImageResult<std::optional<ColorProfile>>::failure(validated_profile.error());
    }

    return ImageResult<std::optional<ColorProfile>>::success(std::move(color_profile));
}

[[nodiscard]] ImageResult<DecodedImage> make_failure(ImageErrorCode code, std::string message)
{
    return ImageResult<DecodedImage>::failure(ImageError{
        .code    = code,
        .message = std::move(message),
    });
}

} // namespace

ImageFormat JpegDecoder::format() const noexcept
{
    return ImageFormat::Jpeg;
}

ImageResult<DecodedImage> JpegDecoder::decode(const std::filesystem::path &path,
                                              const DecodeOptions         &options)
{
    if (path.empty()) {
        return make_failure(ImageErrorCode::InvalidInput, "JPEG input path cannot be empty.");
    }

    InputFilePointer input(open_binary_read_file(path), &std::fclose);
    if (!input) {
        return make_failure(ImageErrorCode::ReadFailed,
                            "Could not open JPEG input file for reading.");
    }

    try {
        std::array<char, WATERMARK_JPEG_ERROR_MESSAGE_CAPACITY> error_message{};
        WatermarkJpegDecoderState                              *raw_state = nullptr;
        auto status = watermark_jpeg_decoder_open(input.get(),
                                                  options.target_long_edge.value_or(0),
                                                  &raw_state,
                                                  error_message.data(),
                                                  error_message.size());
        if (status != WATERMARK_JPEG_DECODE_STATUS_SUCCESS) {
            return make_failure(to_image_error_code(status), make_decoder_message(error_message));
        }

        JpegDecoderStatePointer state(raw_state);
        PixelBuffer             pixels(watermark_jpeg_decoder_width(state.get()),
                           watermark_jpeg_decoder_height(state.get()),
                           PixelFormat::Rgb8);
        if (pixels.row_stride() != watermark_jpeg_decoder_row_stride(state.get())) {
            return make_failure(ImageErrorCode::DecodeFailed,
                                "JPEG decoder produced an unexpected RGB row stride.");
        }

        auto color_profile_result = resolve_color_profile(state.get());
        if (!color_profile_result.succeeded()) {
            return make_failure(color_profile_result.error().code,
                                color_profile_result.error().message);
        }

        error_message.fill('\0');
        status =
            watermark_jpeg_decoder_read(state.get(),
                                        reinterpret_cast<unsigned char *>(pixels.row(0).data()),
                                        pixels.row_stride(),
                                        error_message.data(),
                                        error_message.size());
        if (status != WATERMARK_JPEG_DECODE_STATUS_SUCCESS) {
            return make_failure(to_image_error_code(status), make_decoder_message(error_message));
        }

        return ImageResult<DecodedImage>::success(DecodedImage(
            std::move(pixels), ImageFormat::Jpeg, std::move(color_profile_result).take_value()));
    } catch (const std::bad_alloc &) {
        return make_failure(ImageErrorCode::DecodeFailed,
                            "Not enough memory to store decoded JPEG pixels.");
    } catch (const std::overflow_error &) {
        return make_failure(ImageErrorCode::DecodeFailed,
                            "Decoded JPEG dimensions exceed supported memory limits.");
    } catch (const std::exception &exception) {
        return make_failure(ImageErrorCode::DecodeFailed,
                            std::string("JPEG decoding failed: ") + exception.what());
    }
}

ImageResult<DecodedImage> JpegDecoder::decode_bytes(std::span<const std::byte> encoded_bytes,
                                                    const DecodeOptions       &options)
{
    if (encoded_bytes.empty()) {
        return make_failure(ImageErrorCode::InvalidInput, "JPEG input bytes cannot be empty.");
    }

    try {
        std::array<char, WATERMARK_JPEG_ERROR_MESSAGE_CAPACITY> error_message{};
        WatermarkJpegDecoderState                              *raw_state = nullptr;
        const auto status = watermark_jpeg_decoder_open_memory(
            reinterpret_cast<const unsigned char *>(encoded_bytes.data()),
            encoded_bytes.size(),
            options.target_long_edge.value_or(0),
            &raw_state,
            error_message.data(),
            error_message.size());
        if (status != WATERMARK_JPEG_DECODE_STATUS_SUCCESS) {
            return make_failure(to_image_error_code(status), make_decoder_message(error_message));
        }

        JpegDecoderStatePointer state(raw_state);
        PixelBuffer             pixels(watermark_jpeg_decoder_width(state.get()),
                           watermark_jpeg_decoder_height(state.get()),
                           PixelFormat::Rgb8);
        if (pixels.row_stride() != watermark_jpeg_decoder_row_stride(state.get())) {
            return make_failure(ImageErrorCode::DecodeFailed,
                                "JPEG decoder produced an unexpected RGB row stride.");
        }

        auto color_profile_result = resolve_color_profile(state.get());
        if (!color_profile_result.succeeded()) {
            return make_failure(color_profile_result.error().code,
                                color_profile_result.error().message);
        }

        error_message.fill('\0');
        const auto read_status =
            watermark_jpeg_decoder_read(state.get(),
                                        reinterpret_cast<unsigned char *>(pixels.row(0).data()),
                                        pixels.row_stride(),
                                        error_message.data(),
                                        error_message.size());
        if (read_status != WATERMARK_JPEG_DECODE_STATUS_SUCCESS) {
            return make_failure(to_image_error_code(read_status),
                                make_decoder_message(error_message));
        }

        return ImageResult<DecodedImage>::success(DecodedImage(
            std::move(pixels), ImageFormat::Jpeg, std::move(color_profile_result).take_value()));
    } catch (const std::bad_alloc &) {
        return make_failure(ImageErrorCode::DecodeFailed,
                            "Not enough memory to store decoded JPEG pixels.");
    } catch (const std::overflow_error &) {
        return make_failure(ImageErrorCode::DecodeFailed,
                            "Decoded JPEG dimensions exceed supported memory limits.");
    } catch (const std::exception &exception) {
        return make_failure(ImageErrorCode::DecodeFailed,
                            std::string("JPEG decoding failed: ") + exception.what());
    }
}

} // namespace watermark::core
