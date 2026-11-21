#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <limits>
#include <optional>
#include <stdexcept>
#include <string>
#include <type_traits>
#include <utility>

#include "watermark_core/decoded_image.h"
#include "watermark_core/image_codec.h"
#include "watermark_core/image_error.h"
#include "watermark_core/pixel_buffer.h"
#include "watermark_core/pixel_format.h"

#include "../src/rounded_int64_conversion.h"

namespace {

using watermark::core::ColorProfile;
using watermark::core::DecodedImage;
using watermark::core::get_pixel_format_info;
using watermark::core::ImageError;
using watermark::core::ImageErrorCode;
using watermark::core::ImageFormat;
using watermark::core::ImageResult;
using watermark::core::MetadataBlock;
using watermark::core::MetadataBlockKind;
using watermark::core::MetadataBundle;
using watermark::core::PixelBuffer;
using watermark::core::PixelFormat;

static_assert(!std::is_copy_constructible_v<PixelBuffer>);
static_assert(!std::is_copy_assignable_v<PixelBuffer>);
static_assert(std::is_nothrow_move_constructible_v<PixelBuffer>);
static_assert(std::is_nothrow_move_assignable_v<PixelBuffer>);
static_assert(!std::is_copy_constructible_v<DecodedImage>);
static_assert(!std::is_copy_assignable_v<DecodedImage>);
static_assert(std::is_nothrow_move_constructible_v<DecodedImage>);
static_assert(std::is_nothrow_move_assignable_v<DecodedImage>);

static_assert(
    noexcept(watermark::core::detail::try_floor_to_int64(0.0, std::declval<std::int64_t &>())));
static_assert(noexcept(watermark::core::detail::try_ceil_to_int64(0.0,
                                                                  std::declval<std::int64_t &>())));
static_assert(
    noexcept(watermark::core::detail::try_round_to_int64(0.0, std::declval<std::int64_t &>())));

[[nodiscard]] bool verifies_rounded_int64_conversion_boundaries()
{
    struct ConversionCase {
        double       input;
        bool         accepted;
        std::int64_t floor_result;
        std::int64_t ceil_result;
        std::int64_t round_result;
    };

    constexpr double two_pow_63 = 0x1p63;
    constexpr double infinity   = std::numeric_limits<double>::infinity();
    constexpr auto   min_int64  = std::numeric_limits<std::int64_t>::min();
    const std::array cases{
        ConversionCase{0.0, true, 0, 0, 0},
        ConversionCase{-0.0, true, 0, 0, 0},
        ConversionCase{1.0, true, 1, 1, 1},
        ConversionCase{-1.0, true, -1, -1, -1},
        ConversionCase{0.25, true, 0, 1, 0},
        ConversionCase{-0.25, true, -1, 0, 0},
        ConversionCase{1.25, true, 1, 2, 1},
        ConversionCase{-1.25, true, -2, -1, -1},
        ConversionCase{std::nextafter(0.5, -infinity), true, 0, 1, 0},
        ConversionCase{0.5, true, 0, 1, 1},
        ConversionCase{std::nextafter(0.5, infinity), true, 0, 1, 1},
        ConversionCase{std::nextafter(-0.5, -infinity), true, -1, 0, -1},
        ConversionCase{-0.5, true, -1, 0, -1},
        ConversionCase{std::nextafter(-0.5, infinity), true, -1, 0, 0},
        ConversionCase{std::nextafter(1.5, -infinity), true, 1, 2, 1},
        ConversionCase{1.5, true, 1, 2, 2},
        ConversionCase{std::nextafter(1.5, infinity), true, 1, 2, 2},
        ConversionCase{std::nextafter(-1.5, -infinity), true, -2, -1, -2},
        ConversionCase{-1.5, true, -2, -1, -2},
        ConversionCase{std::nextafter(-1.5, infinity), true, -2, -1, -1},
        ConversionCase{std::nextafter(2.5, -infinity), true, 2, 3, 2},
        ConversionCase{2.5, true, 2, 3, 3},
        ConversionCase{std::nextafter(2.5, infinity), true, 2, 3, 3},
        ConversionCase{std::nextafter(-2.5, -infinity), true, -3, -2, -3},
        ConversionCase{-2.5, true, -3, -2, -3},
        ConversionCase{std::nextafter(-2.5, infinity), true, -3, -2, -2},
        ConversionCase{std::numeric_limits<double>::denorm_min(), true, 0, 1, 0},
        ConversionCase{-std::numeric_limits<double>::denorm_min(), true, -1, 0, 0},
        ConversionCase{std::numeric_limits<double>::quiet_NaN(), false, 0, 0, 0},
        ConversionCase{infinity, false, 0, 0, 0},
        ConversionCase{-infinity, false, 0, 0, 0},
        ConversionCase{std::numeric_limits<double>::max(), false, 0, 0, 0},
        ConversionCase{-std::numeric_limits<double>::max(), false, 0, 0, 0},
        // Adjacent binary64 values below +2^63 and above -2^63 are 1024 apart.
        ConversionCase{std::nextafter(two_pow_63, -infinity),
                       true,
                       9223372036854774784LL,
                       9223372036854774784LL,
                       9223372036854774784LL},
        ConversionCase{two_pow_63, false, 0, 0, 0},
        ConversionCase{std::nextafter(two_pow_63, infinity), false, 0, 0, 0},
        ConversionCase{std::nextafter(-two_pow_63, -infinity), false, 0, 0, 0},
        ConversionCase{-two_pow_63, true, min_int64, min_int64, min_int64},
        ConversionCase{std::nextafter(-two_pow_63, infinity),
                       true,
                       -9223372036854774784LL,
                       -9223372036854774784LL,
                       -9223372036854774784LL},
    };
    const std::array converters{
        watermark::core::detail::try_floor_to_int64,
        watermark::core::detail::try_ceil_to_int64,
        watermark::core::detail::try_round_to_int64,
    };

    for (const auto &test_case : cases) {
        const std::array expected_results{
            test_case.floor_result,
            test_case.ceil_result,
            test_case.round_result,
        };
        for (std::size_t i = 0; i < converters.size(); ++i) {
            constexpr std::int64_t sentinel = 137;
            std::int64_t           result   = sentinel;
            if (converters[i](test_case.input, result) != test_case.accepted
                || result != (test_case.accepted ? expected_results[i] : sentinel)) {
                return false;
            }
        }
    }

    return true;
}

template <typename TAction>
[[nodiscard]] bool throws_invalid_argument(TAction &&action)
{
    try {
        std::forward<TAction>(action)();
    } catch (const std::invalid_argument &) {
        return true;
    } catch (...) {
        return false;
    }

    return false;
}

template <typename TAction>
[[nodiscard]] bool throws_overflow_error(TAction &&action)
{
    try {
        std::forward<TAction>(action)();
    } catch (const std::overflow_error &) {
        return true;
    } catch (...) {
        return false;
    }

    return false;
}

[[nodiscard]] bool verifies_pixel_format_info()
{
    const auto rgb8   = get_pixel_format_info(PixelFormat::Rgb8);
    const auto rgba8  = get_pixel_format_info(PixelFormat::Rgba8);
    const auto rgb16  = get_pixel_format_info(PixelFormat::Rgb16);
    const auto rgba16 = get_pixel_format_info(PixelFormat::Rgba16);

    return rgb8.channel_count == 3 && rgb8.bits_per_channel == 8 && rgb8.bytes_per_pixel == 3
           && !rgb8.has_alpha && rgba8.channel_count == 4 && rgba8.bits_per_channel == 8
           && rgba8.bytes_per_pixel == 4 && rgba8.has_alpha && rgb16.channel_count == 3
           && rgb16.bits_per_channel == 16 && rgb16.bytes_per_pixel == 6 && !rgb16.has_alpha
           && rgba16.channel_count == 4 && rgba16.bits_per_channel == 16
           && rgba16.bytes_per_pixel == 8 && rgba16.has_alpha;
}

[[nodiscard]] bool creates_a_tightly_packed_pixel_buffer()
{
    PixelBuffer buffer(3, 2, PixelFormat::Rgba8);
    if (buffer.is_empty() || buffer.width() != 3 || buffer.height() != 2
        || buffer.format() != PixelFormat::Rgba8 || buffer.tight_row_stride() != 12
        || buffer.row_stride() != 12 || buffer.size_bytes() != 24) {
        return false;
    }

    auto first_row                      = buffer.row(0);
    first_row[0]                        = std::byte{0x2A};
    const PixelBuffer &immutable_buffer = buffer;
    return immutable_buffer.row(0)[0] == std::byte{0x2A};
}

[[nodiscard]] bool preserves_an_explicit_row_stride()
{
    PixelBuffer buffer(3, 2, PixelFormat::Rgb8, 16);
    return buffer.tight_row_stride() == 9 && buffer.row_stride() == 16 && buffer.size_bytes() == 32
           && buffer.row(1).size() == 16;
}

[[nodiscard]] bool moves_pixel_buffer_ownership()
{
    PixelBuffer source(2, 2, PixelFormat::Rgb8);
    source.row(0)[0] = std::byte{0x7F};

    PixelBuffer moved(std::move(source));
    if (!source.is_empty() || source.width() != 0 || source.height() != 0
        || moved.size_bytes() != 12 || moved.row(0)[0] != std::byte{0x7F}) {
        return false;
    }

    PixelBuffer assigned(1, 1, PixelFormat::Rgb8);
    assigned = std::move(moved);
    return moved.is_empty() && moved.width() == 0 && assigned.width() == 2 && assigned.height() == 2
           && assigned.row(0)[0] == std::byte{0x7F};
}

[[nodiscard]] bool rejects_invalid_pixel_buffer_shapes()
{
    return throws_invalid_argument([] {
               PixelBuffer buffer(0, 1, PixelFormat::Rgb8);
               static_cast<void>(buffer);
           })
           && throws_invalid_argument([] {
                  PixelBuffer buffer(1, 0, PixelFormat::Rgb8);
                  static_cast<void>(buffer);
              })
           && throws_invalid_argument([] {
                  PixelBuffer buffer(2, 1, PixelFormat::Rgb8, 5);
                  static_cast<void>(buffer);
              })
           && throws_invalid_argument([] {
                  PixelBuffer buffer(1, 1, static_cast<PixelFormat>(99));
                  static_cast<void>(buffer);
              });
}

[[nodiscard]] bool detects_pixel_buffer_size_overflow()
{
    return throws_overflow_error([] {
        PixelBuffer buffer(static_cast<std::size_t>(-1), 2, PixelFormat::Rgba16);
        static_cast<void>(buffer);
    });
}

[[nodiscard]] bool decoded_image_owns_pixels_color_profile_and_metadata()
{
    PixelBuffer pixels(2, 1, PixelFormat::Rgb16);
    pixels.row(0)[0] = std::byte{0x42};

    ColorProfile color_profile{
        .icc_data = {std::byte{0x49}, std::byte{0x43}, std::byte{0x43}},
    };
    MetadataBundle metadata{
        .blocks =
            {
                MetadataBlock{
                    .kind = MetadataBlockKind::Xmp,
                    .data = {std::byte{0x58}, std::byte{0x4D}, std::byte{0x50}},
                },
            },
    };

    DecodedImage image(
        std::move(pixels), ImageFormat::Png, std::move(color_profile), std::move(metadata));
    if (image.source_format() != ImageFormat::Png || image.pixels().format() != PixelFormat::Rgb16
        || image.pixels().row(0)[0] != std::byte{0x42} || !image.color_profile().has_value()
        || image.color_profile()->icc_data.size() != 3 || image.metadata().blocks.size() != 1
        || image.metadata().blocks[0].kind != MetadataBlockKind::Xmp) {
        return false;
    }

    DecodedImage moved(std::move(image));
    return image.pixels().is_empty() && moved.pixels().width() == 2
           && moved.color_profile().has_value()
           && moved.color_profile()->icc_data[0] == std::byte{0x49}
           && moved.metadata().blocks[0].data[2] == std::byte{0x50};
}

[[nodiscard]] bool decoded_image_allows_no_color_profile()
{
    PixelBuffer  pixels(1, 1, PixelFormat::Rgb8);
    DecodedImage image(std::move(pixels), ImageFormat::Jpeg);
    return !image.color_profile().has_value() && image.metadata().blocks.empty();
}

[[nodiscard]] bool image_error_result_carries_a_failure()
{
    const auto failed_result = ImageResult<void>::failure(ImageError{
        .code    = ImageErrorCode::UnsupportedFormat,
        .message = "No codec is registered for this format.",
    });

    return !failed_result.succeeded()
           && failed_result.error().code == ImageErrorCode::UnsupportedFormat
           && failed_result.error().message == "No codec is registered for this format.";
}

} // namespace

int main()
{
    if (!verifies_pixel_format_info()) {
        return 1;
    }

    if (!creates_a_tightly_packed_pixel_buffer()) {
        return 2;
    }

    if (!preserves_an_explicit_row_stride()) {
        return 3;
    }

    if (!moves_pixel_buffer_ownership()) {
        return 4;
    }

    if (!rejects_invalid_pixel_buffer_shapes()) {
        return 5;
    }

    if (!detects_pixel_buffer_size_overflow()) {
        return 6;
    }

    if (!decoded_image_owns_pixels_color_profile_and_metadata()) {
        return 7;
    }

    if (!decoded_image_allows_no_color_profile()) {
        return 8;
    }

    if (!image_error_result_carries_a_failure()) {
        return 9;
    }

    if (!verifies_rounded_int64_conversion_boundaries()) {
        return 10;
    }

    return 0;
}
