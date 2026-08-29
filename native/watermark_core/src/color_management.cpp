#include "watermark_core/color_management.h"

#include <array>
#include <cstddef>
#include <cstdint>
#include <cmath>
#include <cstring>
#include <exception>
#include <limits>
#include <memory>
#include <new>
#include <optional>
#include <string>
#include <utility>
#include <vector>

#include <lcms2.h>

namespace watermark::core {

namespace {

constexpr cmsUInt32Number k_profile_description_capacity = 256;

[[nodiscard]] ImageResult<RgbColorProfile> make_profile_failure(std::string message) {
    return ImageResult<RgbColorProfile>::failure(ImageError {
        .code = ImageErrorCode::InvalidColorProfile,
        .message = std::move(message),
    });
}

[[nodiscard]] ImageResult<ColorTransform> make_transform_failure(
    ImageErrorCode code,
    std::string message) {
    return ImageResult<ColorTransform>::failure(ImageError {
        .code = code,
        .message = std::move(message),
    });
}

[[nodiscard]] ImageResult<void> make_apply_failure(ImageErrorCode code, std::string message) {
    return ImageResult<void>::failure(ImageError {
        .code = code,
        .message = std::move(message),
    });
}

[[nodiscard]] bool is_allowed_rgb_profile_class(cmsProfileClassSignature profile_class) noexcept {
    switch (profile_class) {
    case cmsSigInputClass:
    case cmsSigDisplayClass:
    case cmsSigOutputClass:
    case cmsSigColorSpaceClass:
        return true;
    default:
        return false;
    }
}

[[nodiscard]] std::optional<cmsUInt32Number> to_lcms_format(PixelFormat format) noexcept {
    switch (format) {
    case PixelFormat::Rgb8:
        return TYPE_RGB_8;
    case PixelFormat::Rgba8:
        return TYPE_RGBA_8;
    case PixelFormat::Rgb16:
        return TYPE_RGB_16;
    case PixelFormat::Rgba16:
        return TYPE_RGBA_16;
    default:
        return std::nullopt;
    }
}

[[nodiscard]] std::optional<cmsUInt32Number> to_lcms_intent(
    ColorRenderingIntent intent) noexcept {
    switch (intent) {
    case ColorRenderingIntent::Perceptual:
        return INTENT_PERCEPTUAL;
    case ColorRenderingIntent::RelativeColorimetric:
        return INTENT_RELATIVE_COLORIMETRIC;
    case ColorRenderingIntent::Saturation:
        return INTENT_SATURATION;
    case ColorRenderingIntent::AbsoluteColorimetric:
        return INTENT_ABSOLUTE_COLORIMETRIC;
    default:
        return std::nullopt;
    }
}

[[nodiscard]] bool has_valid_pixel_storage(const PixelBuffer& pixels) noexcept {
    const auto format_info = pixels.format_info();
    if (format_info.bytes_per_pixel == 0 || pixels.width() == 0 || pixels.height() == 0) {
        return false;
    }

    const auto bytes_per_pixel = static_cast<std::size_t>(format_info.bytes_per_pixel);
    if (pixels.width() > std::numeric_limits<std::size_t>::max() / bytes_per_pixel) {
        return false;
    }

    const auto tight_row_stride = pixels.width() * bytes_per_pixel;
    if (pixels.row_stride() < tight_row_stride || pixels.row_stride() == 0) {
        return false;
    }

    if (pixels.height() > std::numeric_limits<std::size_t>::max() / pixels.row_stride()) {
        return false;
    }

    return pixels.size_bytes() >= pixels.height() * pixels.row_stride();
}

[[nodiscard]] std::string read_profile_description(cmsHPROFILE profile) {
    std::array<char, k_profile_description_capacity> description {};
    if (cmsGetProfileInfoASCII(
            profile,
            cmsInfoDescription,
            "en",
            "US",
            description.data(),
            static_cast<cmsUInt32Number>(description.size()))
        == 0
        || description.front() == '\0') {
        return "RGB ICC profile";
    }

    return description.data();
}

[[nodiscard]] std::optional<std::vector<std::byte>> serialize_profile(cmsHPROFILE profile) {
    cmsUInt32Number byte_count = 0;
    if (!cmsSaveProfileToMem(profile, nullptr, &byte_count) || byte_count == 0) {
        return std::nullopt;
    }

    std::vector<std::byte> data(byte_count);
    if (!cmsSaveProfileToMem(profile, data.data(), &byte_count) || byte_count != data.size()) {
        return std::nullopt;
    }

    return data;
}

class ToneCurveDeleter final {
public:
    void operator()(cmsToneCurve* tone_curve) const noexcept {
        if (tone_curve != nullptr) {
            cmsFreeToneCurve(tone_curve);
        }
    }
};

using ToneCurvePointer = std::unique_ptr<cmsToneCurve, ToneCurveDeleter>;

[[nodiscard]] bool is_valid_chromaticity(double x, double y) noexcept {
    return std::isfinite(x)
        && std::isfinite(y)
        && x > 0.0
        && y > 0.0
        && x < 1.0
        && y < 1.0
        && (x + y) <= 1.0;
}

[[nodiscard]] bool has_valid_color_space_definition(
    const RgbColorSpaceDefinition& definition) noexcept {
    return is_valid_chromaticity(definition.white_point_x, definition.white_point_y)
        && is_valid_chromaticity(definition.red_x, definition.red_y)
        && is_valid_chromaticity(definition.green_x, definition.green_y)
        && is_valid_chromaticity(definition.blue_x, definition.blue_y)
        && std::isfinite(definition.transfer_gamma)
        && definition.transfer_gamma > 0.0
        && definition.transfer_gamma <= 16.0;
}

}  // namespace

class RgbColorProfile::Handle final {
public:
    explicit Handle(cmsHPROFILE value) noexcept
        : value(value) {
    }

    ~Handle() {
        if (value != nullptr) {
            cmsCloseProfile(value);
        }
    }

    Handle(const Handle&) = delete;
    Handle& operator=(const Handle&) = delete;

    cmsHPROFILE value = nullptr;
};

RgbColorProfile::RgbColorProfile(
    std::vector<std::byte> icc_data,
    std::string description,
    std::unique_ptr<Handle> handle) noexcept
    : _icc_data(std::move(icc_data)),
      _description(std::move(description)),
      _handle(std::move(handle)) {
}

RgbColorProfile::RgbColorProfile(RgbColorProfile&&) noexcept = default;
RgbColorProfile& RgbColorProfile::operator=(RgbColorProfile&&) noexcept = default;
RgbColorProfile::~RgbColorProfile() = default;

ImageResult<RgbColorProfile> RgbColorProfile::from_icc_bytes(
    const std::vector<std::byte>& icc_data) {
    if (icc_data.empty()) {
        return make_profile_failure("An embedded ICC profile cannot be empty.");
    }

    if (icc_data.size() > std::numeric_limits<cmsUInt32Number>::max()) {
        return make_profile_failure("The embedded ICC profile is too large for Little CMS.");
    }

    try {
        std::unique_ptr<Handle> handle = std::make_unique<Handle>(nullptr);
        handle->value = cmsOpenProfileFromMem(
            icc_data.data(),
            static_cast<cmsUInt32Number>(icc_data.size()));
        if (handle->value == nullptr) {
            return make_profile_failure("The embedded ICC profile could not be parsed.");
        }

        if (cmsGetColorSpace(handle->value) != cmsSigRgbData) {
            return make_profile_failure(
                "The embedded ICC profile is not compatible with RGB/RGBA image pixels.");
        }

        if (!is_allowed_rgb_profile_class(cmsGetDeviceClass(handle->value))) {
            return make_profile_failure(
                "The embedded ICC profile is not an RGB image/device color profile.");
        }

        const auto description = read_profile_description(handle->value);
        return ImageResult<RgbColorProfile>::success(RgbColorProfile(
            icc_data,
            description,
            std::move(handle)));
    } catch (const std::bad_alloc&) {
        return make_profile_failure("Not enough memory to validate the embedded ICC profile.");
    } catch (const std::exception& exception) {
        return make_profile_failure(std::string("ICC validation failed: ") + exception.what());
    }
}

ImageResult<RgbColorProfile> RgbColorProfile::create_srgb() {
    try {
        std::unique_ptr<Handle> handle = std::make_unique<Handle>(nullptr);
        handle->value = cmsCreate_sRGBProfile();
        if (handle->value == nullptr) {
            return make_profile_failure("Little CMS could not create the canonical sRGB profile.");
        }

        const auto serialized = serialize_profile(handle->value);
        if (!serialized.has_value()) {
            return make_profile_failure("The canonical sRGB profile could not be serialized.");
        }

        const auto description = read_profile_description(handle->value);
        RgbColorProfile profile(
            std::move(*serialized),
            description,
            std::move(handle));
        return ImageResult<RgbColorProfile>::success(std::move(profile));
    } catch (const std::bad_alloc&) {
        return make_profile_failure("Not enough memory to create the canonical sRGB profile.");
    } catch (const std::exception& exception) {
        return make_profile_failure(std::string("sRGB profile creation failed: ") + exception.what());
    }
}

ImageResult<RgbColorProfile> RgbColorProfile::from_rgb_color_space(
    const RgbColorSpaceDefinition& definition) {
    if (!has_valid_color_space_definition(definition)) {
        return make_profile_failure(
            "RGB chromaticities and transfer gamma must be finite positive values below one where applicable.");
    }

    try {
        const cmsCIExyY white_point {
            .x = definition.white_point_x,
            .y = definition.white_point_y,
            .Y = 1.0,
        };
        const cmsCIExyYTRIPLE primaries {
            .Red = cmsCIExyY {
                .x = definition.red_x,
                .y = definition.red_y,
                .Y = 1.0,
            },
            .Green = cmsCIExyY {
                .x = definition.green_x,
                .y = definition.green_y,
                .Y = 1.0,
            },
            .Blue = cmsCIExyY {
                .x = definition.blue_x,
                .y = definition.blue_y,
                .Y = 1.0,
            },
        };
        ToneCurvePointer tone_curve(cmsBuildGamma(nullptr, definition.transfer_gamma));
        if (tone_curve == nullptr) {
            return make_profile_failure("Little CMS could not create the PNG gamma transfer curve.");
        }

        std::array<cmsToneCurve*, 3> tone_curves {
            tone_curve.get(),
            tone_curve.get(),
            tone_curve.get(),
        };
        std::unique_ptr<Handle> handle = std::make_unique<Handle>(nullptr);
        handle->value = cmsCreateRGBProfile(
            &white_point,
            &primaries,
            tone_curves.data());
        if (handle->value == nullptr) {
            return make_profile_failure(
                "Little CMS could not create an RGB profile from PNG chromaticities.");
        }

        const auto serialized = serialize_profile(handle->value);
        if (!serialized.has_value()) {
            return make_profile_failure(
                "The RGB profile created from PNG chromaticities could not be serialized.");
        }

        return ImageResult<RgbColorProfile>::success(RgbColorProfile(
            std::move(*serialized),
            "PNG RGB color space",
            std::move(handle)));
    } catch (const std::bad_alloc&) {
        return make_profile_failure("Not enough memory to create the PNG RGB color profile.");
    } catch (const std::exception& exception) {
        return make_profile_failure(
            std::string("PNG RGB profile creation failed: ") + exception.what());
    }
}

const std::vector<std::byte>& RgbColorProfile::icc_data() const noexcept {
    return _icc_data;
}

const std::string& RgbColorProfile::description() const noexcept {
    return _description;
}

void* RgbColorProfile::native_handle() const noexcept {
    return _handle == nullptr ? nullptr : _handle->value;
}

ImageResult<RgbColorProfile> resolve_image_color_profile(const DecodedImage& image) {
    if (!image.color_profile().has_value()) {
        return RgbColorProfile::create_srgb();
    }

    return RgbColorProfile::from_icc_bytes(image.color_profile()->icc_data);
}

class ColorTransform::Handle final {
public:
    explicit Handle(cmsHTRANSFORM value) noexcept
        : value(value) {
    }

    ~Handle() {
        if (value != nullptr) {
            cmsDeleteTransform(value);
        }
    }

    Handle(const Handle&) = delete;
    Handle& operator=(const Handle&) = delete;

    cmsHTRANSFORM value = nullptr;
};

ColorTransform::ColorTransform(PixelFormat format, std::unique_ptr<Handle> handle) noexcept
    : _format(format),
      _handle(std::move(handle)) {
}

ColorTransform::ColorTransform(ColorTransform&&) noexcept = default;
ColorTransform& ColorTransform::operator=(ColorTransform&&) noexcept = default;
ColorTransform::~ColorTransform() = default;

ImageResult<ColorTransform> ColorTransform::create(
    const RgbColorProfile& source,
    const RgbColorProfile& target,
    PixelFormat format,
    ColorRenderingIntent intent) {
    const auto lcms_format = to_lcms_format(format);
    if (!lcms_format.has_value()) {
        return make_transform_failure(
            ImageErrorCode::UnsupportedPixelFormat,
            "Color conversion supports RGB/RGBA 8/16-bit pixel formats only.");
    }

    const auto lcms_intent = to_lcms_intent(intent);
    if (!lcms_intent.has_value()) {
        return make_transform_failure(
            ImageErrorCode::InvalidInput,
            "The requested color rendering intent is not supported.");
    }

    const auto source_handle = static_cast<cmsHPROFILE>(source.native_handle());
    const auto target_handle = static_cast<cmsHPROFILE>(target.native_handle());
    if (source_handle == nullptr || target_handle == nullptr) {
        return make_transform_failure(
            ImageErrorCode::InvalidColorProfile,
            "A color transform requires valid source and target RGB profiles.");
    }

    try {
        std::unique_ptr<Handle> handle = std::make_unique<Handle>(nullptr);
        handle->value = cmsCreateTransform(
            source_handle,
            *lcms_format,
            target_handle,
            *lcms_format,
            *lcms_intent,
            cmsFLAGS_BLACKPOINTCOMPENSATION | cmsFLAGS_COPY_ALPHA);
        if (handle->value == nullptr) {
            return make_transform_failure(
                ImageErrorCode::InvalidColorProfile,
                "Little CMS could not create a transform between the RGB profiles.");
        }

        return ImageResult<ColorTransform>::success(ColorTransform(
            format,
            std::move(handle)));
    } catch (const std::bad_alloc&) {
        return make_transform_failure(
            ImageErrorCode::EncodeFailed,
            "Not enough memory to create the color transform.");
    } catch (const std::exception& exception) {
        return make_transform_failure(
            ImageErrorCode::InvalidColorProfile,
            std::string("Color transform creation failed: ") + exception.what());
    }
}

ImageResult<void> ColorTransform::apply(
    const PixelBuffer& source,
    PixelBuffer& destination) const {
    if (_handle == nullptr || _handle->value == nullptr) {
        return make_apply_failure(
            ImageErrorCode::InvalidInput,
            "The color transform is no longer available.");
    }

    if (source.format() != _format || destination.format() != _format) {
        return make_apply_failure(
            ImageErrorCode::UnsupportedPixelFormat,
            "The source and destination formats must match the color transform format.");
    }

    if (source.width() != destination.width() || source.height() != destination.height()) {
        return make_apply_failure(
            ImageErrorCode::InvalidInput,
            "The source and destination dimensions must match for color conversion.");
    }

    if (!has_valid_pixel_storage(source) || !has_valid_pixel_storage(destination)) {
        return make_apply_failure(
            ImageErrorCode::InvalidInput,
            "The source or destination pixel storage is not valid for color conversion.");
    }

    if (std::addressof(source) == std::addressof(destination)) {
        return make_apply_failure(
            ImageErrorCode::InvalidInput,
            "Color conversion requires distinct source and destination pixel buffers.");
    }

    if (source.width() > std::numeric_limits<cmsUInt32Number>::max()
        || source.height() > std::numeric_limits<cmsUInt32Number>::max()
        || source.row_stride() > std::numeric_limits<cmsUInt32Number>::max()
        || destination.row_stride() > std::numeric_limits<cmsUInt32Number>::max()) {
        return make_apply_failure(
            ImageErrorCode::InvalidInput,
            "The pixel layout exceeds Little CMS conversion limits.");
    }

    try {
        const auto format_info = get_pixel_format_info(_format);
        if (format_info.bits_per_channel == 16) {
            const auto tight_row_stride = source.tight_row_stride();
            const auto sample_count = tight_row_stride / sizeof(std::uint16_t);
            std::vector<std::uint16_t> source_row(sample_count);
            std::vector<std::uint16_t> destination_row(sample_count);
            for (std::size_t row_index = 0; row_index < source.height(); ++row_index) {
                const auto source_bytes = source.row(row_index);
                auto destination_bytes = destination.row(row_index);
                std::memcpy(source_row.data(), source_bytes.data(), tight_row_stride);
                cmsDoTransform(
                    _handle->value,
                    source_row.data(),
                    destination_row.data(),
                    static_cast<cmsUInt32Number>(source.width()));
                std::memcpy(destination_bytes.data(), destination_row.data(), tight_row_stride);
            }
        } else {
            cmsDoTransformLineStride(
                _handle->value,
                source.row(0).data(),
                destination.row(0).data(),
                static_cast<cmsUInt32Number>(source.width()),
                static_cast<cmsUInt32Number>(source.height()),
                static_cast<cmsUInt32Number>(source.row_stride()),
                static_cast<cmsUInt32Number>(destination.row_stride()),
                0,
                0);
        }
        return ImageResult<void>::success();
    } catch (const std::bad_alloc&) {
        return make_apply_failure(
            ImageErrorCode::EncodeFailed,
            "Not enough memory to convert 16-bit pixel rows between color profiles.");
    } catch (const std::exception& exception) {
        return make_apply_failure(
            ImageErrorCode::EncodeFailed,
            std::string("Color conversion failed: ") + exception.what());
    }
}

}  // namespace watermark::core
