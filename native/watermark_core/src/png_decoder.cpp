#include "watermark_core/png_decoder.h"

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

#include "png_decode_bridge.h"
#include "watermark_core/color_management.h"

namespace watermark::core {

namespace {

class PngDecoderStateDeleter {
public:
    void operator()(WatermarkPngDecoderState *state) const noexcept
    {
        watermark_png_decoder_destroy(state);
    }
};

using PngDecoderStatePointer = std::unique_ptr<WatermarkPngDecoderState, PngDecoderStateDeleter>;
using InputFilePointer       = std::unique_ptr<std::FILE, decltype(&std::fclose)>;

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

[[nodiscard]] ImageErrorCode to_image_error_code(WatermarkPngDecodeStatus status) noexcept
{
    switch (status) {
        case WATERMARK_PNG_DECODE_STATUS_INVALID_IMAGE:
            return ImageErrorCode::InvalidImageData;
        case WATERMARK_PNG_DECODE_STATUS_UNSUPPORTED_PIXEL_FORMAT:
            return ImageErrorCode::UnsupportedPixelFormat;
        case WATERMARK_PNG_DECODE_STATUS_DECODE_FAILED:
        case WATERMARK_PNG_DECODE_STATUS_SUCCESS:
        default:
            return ImageErrorCode::DecodeFailed;
    }
}

[[nodiscard]] std::string
make_decoder_message(const std::array<char, WATERMARK_PNG_ERROR_MESSAGE_CAPACITY> &message)
{
    if (message.front() == '\0') {
        return "PNG decoder failed.";
    }

    return message.data();
}

[[nodiscard]] std::optional<PixelFormat> to_pixel_format(WatermarkPngPixelFormat format) noexcept
{
    switch (format) {
        case WATERMARK_PNG_PIXEL_FORMAT_RGB8:
            return PixelFormat::Rgb8;
        case WATERMARK_PNG_PIXEL_FORMAT_RGBA8:
            return PixelFormat::Rgba8;
        case WATERMARK_PNG_PIXEL_FORMAT_RGB16:
            return PixelFormat::Rgb16;
        case WATERMARK_PNG_PIXEL_FORMAT_RGBA16:
            return PixelFormat::Rgba16;
        case WATERMARK_PNG_PIXEL_FORMAT_UNKNOWN:
        default:
            return std::nullopt;
    }
}

[[nodiscard]] ImageResult<std::optional<ColorProfile>>
resolve_color_profile(const WatermarkPngDecoderState *state)
{
    const auto *icc_data = watermark_png_decoder_icc_data(state);
    const auto  icc_size = watermark_png_decoder_icc_size(state);
    if (icc_data != nullptr && icc_size > 0) {
        ColorProfile color_profile;
        color_profile.icc_data.resize(icc_size);
        std::memcpy(color_profile.icc_data.data(), icc_data, icc_size);
        const auto validated_profile = RgbColorProfile::from_icc_bytes(color_profile.icc_data);
        if (!validated_profile.succeeded()) {
            return ImageResult<std::optional<ColorProfile>>::failure(validated_profile.error());
        }

        return ImageResult<std::optional<ColorProfile>>::success(std::move(color_profile));
    }

    if (watermark_png_decoder_has_srgb(state) != 0) {
        const auto srgb_profile = RgbColorProfile::create_srgb();
        if (!srgb_profile.succeeded()) {
            return ImageResult<std::optional<ColorProfile>>::failure(srgb_profile.error());
        }

        return ImageResult<std::optional<ColorProfile>>::success(ColorProfile{
            .icc_data = srgb_profile.value().icc_data(),
        });
    }

    const auto has_gamma          = watermark_png_decoder_has_gamma(state) != 0;
    const auto has_chromaticities = watermark_png_decoder_has_chromaticities(state) != 0;
    const auto has_gamma_chromaticities =
        watermark_png_decoder_has_gamma_chromaticities(state) != 0;
    if (has_gamma_chromaticities) {
        const auto file_gamma  = watermark_png_decoder_file_gamma(state);
        const auto rgb_profile = RgbColorProfile::from_rgb_color_space(RgbColorSpaceDefinition{
            .white_point_x  = watermark_png_decoder_white_point_x(state),
            .white_point_y  = watermark_png_decoder_white_point_y(state),
            .red_x          = watermark_png_decoder_red_x(state),
            .red_y          = watermark_png_decoder_red_y(state),
            .green_x        = watermark_png_decoder_green_x(state),
            .green_y        = watermark_png_decoder_green_y(state),
            .blue_x         = watermark_png_decoder_blue_x(state),
            .blue_y         = watermark_png_decoder_blue_y(state),
            .transfer_gamma = 1.0 / file_gamma,
        });
        if (!rgb_profile.succeeded()) {
            return ImageResult<std::optional<ColorProfile>>::failure(rgb_profile.error());
        }

        return ImageResult<std::optional<ColorProfile>>::success(ColorProfile{
            .icc_data = rgb_profile.value().icc_data(),
        });
    }

    if (has_gamma || has_chromaticities) {
        return ImageResult<std::optional<ColorProfile>>::failure(ImageError{
            .code    = ImageErrorCode::InvalidColorProfile,
            .message = "PNG gAMA and cHRM declarations must be complete or accompanied by an "
                       "embedded iCCP profile.",
        });
    }

    return ImageResult<std::optional<ColorProfile>>::success(std::nullopt);
}

[[nodiscard]] ImageResult<DecodedImage> make_failure(ImageErrorCode code, std::string message)
{
    return ImageResult<DecodedImage>::failure(ImageError{
        .code    = code,
        .message = std::move(message),
    });
}

} // namespace

ImageFormat PngDecoder::format() const noexcept
{
    return ImageFormat::Png;
}

ImageResult<DecodedImage> PngDecoder::decode(const std::filesystem::path &path,
                                             const DecodeOptions         &options)
{
    static_cast<void>(options);

    if (path.empty()) {
        return make_failure(ImageErrorCode::InvalidInput, "PNG input path cannot be empty.");
    }

    InputFilePointer input(open_binary_read_file(path), &std::fclose);
    if (!input) {
        return make_failure(ImageErrorCode::ReadFailed,
                            "Could not open PNG input file for reading.");
    }

    try {
        std::array<char, WATERMARK_PNG_ERROR_MESSAGE_CAPACITY> error_message{};
        WatermarkPngDecoderState                              *raw_state = nullptr;
        auto                                                   status = watermark_png_decoder_open(
            input.get(), &raw_state, error_message.data(), error_message.size());
        if (status != WATERMARK_PNG_DECODE_STATUS_SUCCESS) {
            return make_failure(to_image_error_code(status), make_decoder_message(error_message));
        }

        PngDecoderStatePointer state(raw_state);
        const auto pixel_format = to_pixel_format(watermark_png_decoder_pixel_format(state.get()));
        if (!pixel_format.has_value()) {
            return make_failure(ImageErrorCode::UnsupportedPixelFormat,
                                "PNG decoder produced an unsupported pixel layout.");
        }

        PixelBuffer pixels(watermark_png_decoder_width(state.get()),
                           watermark_png_decoder_height(state.get()),
                           *pixel_format);
        if (pixels.row_stride() != watermark_png_decoder_row_stride(state.get())) {
            return make_failure(ImageErrorCode::DecodeFailed,
                                "PNG decoder produced an unexpected pixel row stride.");
        }

        auto color_profile_result = resolve_color_profile(state.get());
        if (!color_profile_result.succeeded()) {
            return make_failure(color_profile_result.error().code,
                                color_profile_result.error().message);
        }

        error_message.fill('\0');
        status = watermark_png_decoder_read(state.get(),
                                            reinterpret_cast<unsigned char *>(pixels.row(0).data()),
                                            pixels.row_stride(),
                                            error_message.data(),
                                            error_message.size());
        if (status != WATERMARK_PNG_DECODE_STATUS_SUCCESS) {
            return make_failure(to_image_error_code(status), make_decoder_message(error_message));
        }

        return ImageResult<DecodedImage>::success(DecodedImage(
            std::move(pixels), ImageFormat::Png, std::move(color_profile_result).take_value()));
    } catch (const std::bad_alloc &) {
        return make_failure(ImageErrorCode::DecodeFailed,
                            "Not enough memory to store decoded PNG pixels.");
    } catch (const std::overflow_error &) {
        return make_failure(ImageErrorCode::DecodeFailed,
                            "Decoded PNG dimensions exceed supported memory limits.");
    } catch (const std::exception &exception) {
        return make_failure(ImageErrorCode::DecodeFailed,
                            std::string("PNG decoding failed: ") + exception.what());
    }
}

} // namespace watermark::core
