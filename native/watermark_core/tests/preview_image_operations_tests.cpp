#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <iostream>
#include <optional>
#include <stdexcept>
#include <string_view>
#include <utility>
#include <vector>

#include "preview_image_operations.h"

namespace {

using watermark::core::ColorProfile;
using watermark::core::DecodedImage;
using watermark::core::ImageFormat;
using watermark::core::MetadataBlock;
using watermark::core::MetadataBlockKind;
using watermark::core::MetadataBundle;
using watermark::core::PixelBuffer;
using watermark::core::PixelFormat;
using watermark::renderer::detail::load_u16;
using watermark::renderer::detail::orient_source;
using watermark::renderer::detail::pack_bgra8_premultiplied;
using watermark::renderer::detail::premultiply;
using watermark::renderer::detail::read_channel;
using watermark::renderer::detail::reduce_to_u8;
using watermark::renderer::detail::write_channel;

constexpr std::array<PixelFormat, 4> k_formats{
    PixelFormat::Rgb8,
    PixelFormat::Rgba8,
    PixelFormat::Rgb16,
    PixelFormat::Rgba16,
};

struct OrientationReference {
    std::uint32_t              orientation;
    std::size_t                width;
    std::size_t                height;
    std::array<std::size_t, 6> source_pixels;
};

// The source is A B C / D E F. These explicit row-major permutations are
// independent of the production coordinate calculations.
constexpr std::array<OrientationReference, 8> k_orientations{{
    {PREVIEW_IMAGE_ORIENTATION_NORMAL, 3, 2, {0, 1, 2, 3, 4, 5}},
    {PREVIEW_IMAGE_ORIENTATION_FLIP_HORIZONTAL, 3, 2, {2, 1, 0, 5, 4, 3}},
    {PREVIEW_IMAGE_ORIENTATION_ROTATE_180, 3, 2, {5, 4, 3, 2, 1, 0}},
    {PREVIEW_IMAGE_ORIENTATION_FLIP_VERTICAL, 3, 2, {3, 4, 5, 0, 1, 2}},
    {PREVIEW_IMAGE_ORIENTATION_TRANSPOSE, 2, 3, {0, 3, 1, 4, 2, 5}},
    {PREVIEW_IMAGE_ORIENTATION_ROTATE_90_CLOCKWISE, 2, 3, {3, 0, 4, 1, 5, 2}},
    {PREVIEW_IMAGE_ORIENTATION_TRANSVERSE, 2, 3, {5, 2, 4, 1, 3, 0}},
    {PREVIEW_IMAGE_ORIENTATION_ROTATE_90_COUNTERCLOCKWISE, 2, 3, {2, 5, 1, 4, 0, 3}},
}};

struct ErrorMessages {
    const char *source;
    const char *orientation;
};

constexpr std::array<ErrorMessages, 2> k_error_messages{{
    {"Preview proxy source pixels are invalid.", "Preview image orientation is invalid."},
    {"Thumbnail source pixels are invalid.", "Thumbnail image orientation is invalid."},
}};

[[nodiscard]] std::uint16_t
reference_sample(std::size_t pixel, std::size_t channel, std::uint8_t bits_per_channel)
{
    if (channel == 3 && pixel == 0) {
        return 0;
    }
    if (channel == 3 && pixel == 5) {
        return bits_per_channel == 8 ? 255 : 65535;
    }
    return bits_per_channel == 8
               ? static_cast<std::uint16_t>((pixel * 29U + channel * 47U + 11U) % 256U)
               : static_cast<std::uint16_t>((pixel * 7001U + channel * 13007U + 257U) % 65536U);
}

[[nodiscard]] PixelBuffer make_source_pixels(PixelFormat format, std::size_t padding)
{
    const auto  info = watermark::core::get_pixel_format_info(format);
    PixelBuffer pixels(3, 2, format, 3U * info.bytes_per_pixel + padding);
    for (std::size_t y = 0; y < 2; ++y) {
        auto row = pixels.row(y);
        std::fill(row.begin(), row.end(), std::byte{0xCD});
        for (std::size_t x = 0; x < 3; ++x) {
            for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                const auto sample = reference_sample(y * 3U + x, channel, info.bits_per_channel);
                const auto offset =
                    x * info.bytes_per_pixel + channel * (info.bits_per_channel / 8U);
                if (info.bits_per_channel == 8) {
                    row[offset] = std::byte{static_cast<std::uint8_t>(sample)};
                } else {
                    std::memcpy(row.data() + offset, &sample, sizeof(sample));
                }
            }
        }
    }
    return pixels;
}

[[nodiscard]] bool verifies_orientation_reference_matrix()
{
    for (const auto format : k_formats) {
        for (const auto padding : {0U, 5U}) {
            for (const auto &reference : k_orientations) {
                auto       pixels          = make_source_pixels(format, padding);
                const auto bytes_per_pixel = pixels.format_info().bytes_per_pixel;
                const auto source_stride   = pixels.row_stride();
                std::array<std::array<std::byte, 8>, 6> expected_pixels{};
                for (std::size_t pixel = 0; pixel < expected_pixels.size(); ++pixel) {
                    std::memcpy(expected_pixels[pixel].data(),
                                pixels.row(pixel / 3U).data() + (pixel % 3U) * bytes_per_pixel,
                                bytes_per_pixel);
                }
                DecodedImage source(
                    std::move(pixels),
                    ImageFormat::Png,
                    ColorProfile{.icc_data = {std::byte{0x00}, std::byte{0x81}, std::byte{0xFE}}},
                    MetadataBundle{.blocks = {
                                       MetadataBlock{.kind = MetadataBlockKind::Xmp,
                                                     .data = {std::byte{0x23}}},
                                   }});
                const auto *source_data         = source.pixels().row(0).data();
                const auto *source_profile_data = source.color_profile()->icc_data.data();
                auto        oriented            = orient_source(std::move(source),
                                              reference.orientation,
                                              k_error_messages[0].source,
                                              k_error_messages[0].orientation);
                const auto &output              = oriented.pixels();
                if (output.width() != reference.width || output.height() != reference.height
                    || output.format() != format || oriented.source_format() != ImageFormat::Png
                    || !oriented.color_profile().has_value()
                    || oriented.color_profile()->icc_data != ColorProfile {
                        .icc_data = { std::byte { 0x00 }, std::byte { 0x81 }, std::byte { 0xFE } },
                    }.icc_data) {
                    return false;
                }
                if (reference.orientation == PREVIEW_IMAGE_ORIENTATION_NORMAL) {
                    if (output.row(0).data() != source_data || output.row_stride() != source_stride
                        || oriented.color_profile()->icc_data.data() != source_profile_data
                        || oriented.metadata().blocks.size() != 1) {
                        return false;
                    }
                    for (std::size_t y = 0; y < output.height(); ++y) {
                        const auto row = output.row(y);
                        if (!std::all_of(
                                row.begin() + output.tight_row_stride(),
                                row.end(),
                                [](std::byte value) { return value == std::byte{0xCD}; })) {
                            return false;
                        }
                    }
                } else if (output.row_stride() != output.tight_row_stride()
                           || !oriented.metadata().blocks.empty()) {
                    return false;
                }
                for (std::size_t pixel = 0; pixel < reference.source_pixels.size(); ++pixel) {
                    const auto row = output.row(pixel / reference.width);
                    if (std::memcmp(row.data() + (pixel % reference.width) * bytes_per_pixel,
                                    expected_pixels[reference.source_pixels[pixel]].data(),
                                    bytes_per_pixel)
                        != 0) {
                        return false;
                    }
                }
            }
        }
    }
    return true;
}

[[nodiscard]] bool verifies_channel_access_and_padding()
{
    for (const auto format : k_formats) {
        auto       pixels = make_source_pixels(format, 5);
        const auto info   = pixels.format_info();
        for (std::size_t y = 0; y < pixels.height(); ++y) {
            for (std::size_t x = 0; x < pixels.width(); ++x) {
                for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                    if (read_channel(pixels, x, y, channel)
                        != reference_sample(y * 3U + x, channel, info.bits_per_channel)) {
                        return false;
                    }
                    write_channel(pixels, x, y, channel, 0xAB34);
                    const auto row = pixels.row(y);
                    const auto offset =
                        x * info.bytes_per_pixel + channel * (info.bits_per_channel / 8U);
                    if (info.bits_per_channel == 8) {
                        if (row[offset] != std::byte{0x34}) {
                            return false;
                        }
                    } else {
                        std::uint16_t actual = 0;
                        std::memcpy(&actual, row.data() + offset, sizeof(actual));
                        if (actual != 0xAB34) {
                            return false;
                        }
                    }
                }
            }
            const auto row = pixels.row(y);
            if (!std::all_of(row.begin() + pixels.tight_row_stride(),
                             row.end(),
                             [](std::byte value) { return value == std::byte{0xCD}; })) {
                return false;
            }
        }
    }
    return true;
}

[[nodiscard]] bool verifies_unaligned_u16_reads()
{
    alignas(std::uint16_t) std::array<std::byte, 6> bytes{
        std::byte{0xCD},
        std::byte{0xCD},
        std::byte{0xCD},
        std::byte{0xCD},
        std::byte{0xCD},
        std::byte{0xCD},
    };
    const std::uint16_t first  = 0xAB34;
    const std::uint16_t second = 0xFEDC;
    std::memcpy(bytes.data() + 1, &first, sizeof(first));
    std::memcpy(bytes.data() + 3, &second, sizeof(second));
    const auto original = bytes;
    return load_u16(bytes.data() + 1) == 0xAB34 && load_u16(bytes.data() + 3) == 0xFEDC
           && bytes == original;
}

[[nodiscard]] bool rejects_channel_rows_without_mutation()
{
    const auto rejects_rows = [](PixelBuffer &pixels) {
        std::vector<std::byte> original;
        for (std::size_t y = 0; y < pixels.height(); ++y) {
            const auto row = pixels.row(y);
            original.insert(original.end(), row.begin(), row.end());
        }
        for (const auto y : {pixels.height(), pixels.height() + 1U}) {
            try {
                static_cast<void>(read_channel(pixels, 0, y, 0));
                return false;
            } catch (const std::out_of_range &exception) {
                if (std::string_view(exception.what())
                    != "Pixel buffer row index is outside the image.") {
                    return false;
                }
            }
            try {
                write_channel(pixels, 0, y, 0, 0xAB34);
                return false;
            } catch (const std::out_of_range &exception) {
                if (std::string_view(exception.what())
                    != "Pixel buffer row index is outside the image.") {
                    return false;
                }
            }
            for (std::size_t valid_y = 0; valid_y < pixels.height(); ++valid_y) {
                const auto row = pixels.row(valid_y);
                if (!std::equal(
                        row.begin(), row.end(), original.begin() + valid_y * pixels.row_stride())) {
                    return false;
                }
            }
        }
        return true;
    };
    for (const auto format : k_formats) {
        auto pixels = make_source_pixels(format, 5);
        if (!rejects_rows(pixels)) {
            return false;
        }
    }
    PixelBuffer empty;
    return rejects_rows(empty) && empty.is_empty() && empty.width() == 0 && empty.height() == 0
           && empty.size_bytes() == 0;
}

[[nodiscard]] bool copies_owned_color_profile_bytes()
{
    DecodedImage no_profile(make_source_pixels(PixelFormat::Rgb8, 0), ImageFormat::Jpeg);
    const auto   copied_no_profile = no_profile.color_profile();
    if (copied_no_profile.has_value()) {
        return false;
    }
    DecodedImage source(make_source_pixels(PixelFormat::Rgb8, 0),
                        ImageFormat::Jpeg,
                        ColorProfile{.icc_data = {std::byte{0x17}, std::byte{0xE8}}});
    auto         copied = source.color_profile();
    if (!copied.has_value() || copied->icc_data != source.color_profile()->icc_data
        || copied->icc_data.data() == source.color_profile()->icc_data.data()) {
        return false;
    }
    copied->icc_data[0] = std::byte{0xFF};
    return source.color_profile()->icc_data[0] == std::byte{0x17};
}

[[nodiscard]] bool preserves_constructor_color_profile_optional_states()
{
    const DecodedImage no_profile(make_source_pixels(PixelFormat::Rgb8, 0), ImageFormat::Jpeg);
    const DecodedImage copied_no_profile(make_source_pixels(PixelFormat::Rgb8, 0),
                                         no_profile.source_format(),
                                         no_profile.color_profile());
    if (copied_no_profile.color_profile().has_value()) {
        return false;
    }

    const DecodedImage empty_profile(
        make_source_pixels(PixelFormat::Rgb8, 0), ImageFormat::Png, ColorProfile{});
    const DecodedImage copied_empty_profile(make_source_pixels(PixelFormat::Rgb8, 0),
                                            empty_profile.source_format(),
                                            empty_profile.color_profile());
    return copied_empty_profile.color_profile().has_value()
           && copied_empty_profile.color_profile()->icc_data.empty()
           && empty_profile.color_profile().has_value()
           && empty_profile.color_profile()->icc_data.empty();
}

[[nodiscard]] bool constructor_profile_copies_outlive_the_source()
{
    const std::vector<std::byte> expected{
        std::byte{0x17},
        std::byte{0xE8},
        std::byte{0x00},
        std::byte{0xFF},
    };
    std::optional<DecodedImage> first;
    std::optional<DecodedImage> second;
    {
        const DecodedImage source(make_source_pixels(PixelFormat::Rgb8, 0),
                                  ImageFormat::Jpeg,
                                  ColorProfile{.icc_data = expected});
        first.emplace(make_source_pixels(PixelFormat::Rgb8, 0),
                      source.source_format(),
                      source.color_profile());
        second.emplace(make_source_pixels(PixelFormat::Rgb8, 0),
                       source.source_format(),
                       source.color_profile());
        if (!first->color_profile().has_value() || !second->color_profile().has_value()
            || first->color_profile()->icc_data != expected
            || second->color_profile()->icc_data != expected
            || first->color_profile()->icc_data.data() == source.color_profile()->icc_data.data()
            || second->color_profile()->icc_data.data() == source.color_profile()->icc_data.data()
            || first->color_profile()->icc_data.data()
                   == second->color_profile()->icc_data.data()) {
            return false;
        }
    }
    return first->source_format() == ImageFormat::Jpeg
           && second->source_format() == ImageFormat::Jpeg
           && first->color_profile()->icc_data == expected
           && second->color_profile()->icc_data == expected;
}

[[nodiscard]] bool verifies_bgra_reference_bytes()
{
    constexpr std::array<std::array<std::uint16_t, 4>, 4> samples8{{
        {200, 100, 50, 0},
        {10, 20, 30, 128},
        {255, 127, 1, 255},
        {1, 0, 128, 1},
    }};
    constexpr std::array<std::array<std::uint16_t, 4>, 4> samples16{{
        {65535, 32768, 128, 0},
        {129, 257, 65535, 32768},
        {65407, 65406, 32767, 65535},
        {257, 0, 32768, 129},
    }};
    constexpr std::array<std::uint8_t, 16>                rgb8_expected{
        50,
        100,
        200,
        255,
        30,
        20,
        10,
        255,
        1,
        127,
        255,
        255,
        128,
        0,
        1,
        255,
    };
    constexpr std::array<std::uint8_t, 16> rgba8_expected{
        0,
        0,
        0,
        0,
        15,
        10,
        5,
        128,
        1,
        127,
        255,
        255,
        1,
        0,
        0,
        1,
    };
    constexpr std::array<std::uint8_t, 16> rgb16_expected{
        0,
        128,
        255,
        255,
        255,
        1,
        1,
        255,
        127,
        254,
        255,
        255,
        128,
        0,
        1,
        255,
    };
    constexpr std::array<std::uint8_t, 16> rgba16_expected{
        0,
        0,
        0,
        0,
        128,
        1,
        1,
        128,
        127,
        254,
        255,
        255,
        1,
        0,
        0,
        1,
    };
    for (const auto format : k_formats) {
        const auto  info     = watermark::core::get_pixel_format_info(format);
        const auto &samples  = info.bits_per_channel == 8 ? samples8 : samples16;
        const auto &expected = format == PixelFormat::Rgb8    ? rgb8_expected
                               : format == PixelFormat::Rgba8 ? rgba8_expected
                               : format == PixelFormat::Rgb16 ? rgb16_expected
                                                              : rgba16_expected;
        for (const auto padding : {0U, 5U}) {
            PixelBuffer            pixels(2, 2, format, 2U * info.bytes_per_pixel + padding);
            std::vector<std::byte> original_bytes;
            for (std::size_t y = 0; y < pixels.height(); ++y) {
                auto row = pixels.row(y);
                std::fill(row.begin(), row.end(), std::byte{0xCD});
                for (std::size_t x = 0; x < pixels.width(); ++x) {
                    for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                        const auto sample = samples[y * 2U + x][channel];
                        const auto offset =
                            x * info.bytes_per_pixel + channel * (info.bits_per_channel / 8U);
                        if (info.bits_per_channel == 8) {
                            row[offset] = std::byte{static_cast<std::uint8_t>(sample)};
                        } else {
                            std::memcpy(row.data() + offset, &sample, sizeof(sample));
                        }
                    }
                }
                original_bytes.insert(original_bytes.end(), row.begin(), row.end());
            }
            std::vector<std::uint8_t> packed{0xA5};
            if (!pack_bgra8_premultiplied(pixels, 8, expected.size(), packed)
                || packed.size() != expected.size()
                || !std::equal(packed.begin(), packed.end(), expected.begin())) {
                return false;
            }
            for (std::size_t y = 0; y < pixels.height(); ++y) {
                const auto row = pixels.row(y);
                if (std::memcmp(
                        row.data(), original_bytes.data() + y * pixels.row_stride(), row.size())
                    != 0) {
                    return false;
                }
            }
        }
    }
    return true;
}

[[nodiscard]] bool verifies_rounding_against_mathematical_reference()
{
    for (std::uint32_t sample = 0; sample <= 65535U; ++sample) {
        const auto reference =
            static_cast<std::uint8_t>(std::lround((static_cast<double>(sample) / 65535.0) * 255.0));
        if (reduce_to_u8(static_cast<std::uint16_t>(sample)) != reference) {
            return false;
        }
    }
    for (std::uint32_t component = 0; component <= 255U; ++component) {
        for (std::uint32_t alpha = 0; alpha <= 255U; ++alpha) {
            const auto reference = static_cast<std::uint8_t>(
                std::lround(static_cast<double>(component) * (static_cast<double>(alpha) / 255.0)));
            if (premultiply(static_cast<std::uint8_t>(component), static_cast<std::uint8_t>(alpha))
                != reference) {
                return false;
            }
        }
    }
    return true;
}

[[nodiscard]] DecodedImage make_moved_from_source()
{
    DecodedImage source(make_source_pixels(PixelFormat::Rgb8, 0), ImageFormat::Png);
    // Empty storage is reachable after a move, while direct construction with
    // an empty PixelBuffer is rejected by DecodedImage's constructor.
    auto owner = std::move(source);
    static_cast<void>(owner);
    return source;
}

[[nodiscard]] bool rejects_with_original_error_order()
{
    for (const auto &messages : k_error_messages) {
        auto empty = orient_source(make_moved_from_source(),
                                   PREVIEW_IMAGE_ORIENTATION_NORMAL,
                                   messages.source,
                                   messages.orientation);
        if (!empty.pixels().is_empty()) {
            return false;
        }
        for (const auto orientation : {0U, 9U}) {
            for (const auto valid_source : {false, true}) {
                try {
                    auto result = orient_source(
                        valid_source ? DecodedImage(make_source_pixels(PixelFormat::Rgb8, 0),
                                                    ImageFormat::Png)
                                     : make_moved_from_source(),
                        orientation,
                        messages.source,
                        messages.orientation);
                    static_cast<void>(result);
                    return false;
                } catch (const std::invalid_argument &exception) {
                    if (std::string_view(exception.what())
                        != (valid_source ? messages.orientation : messages.source)) {
                        return false;
                    }
                }
            }
        }
    }
    return true;
}

} // namespace

int main()
{
    try {
        if (!verifies_orientation_reference_matrix()) {
            std::cerr << "The orientation reference matrix failed.\n";
            return 1;
        }
        if (!verifies_channel_access_and_padding()) {
            std::cerr << "Channel access or padding preservation failed.\n";
            return 2;
        }
        if (!copies_owned_color_profile_bytes()) {
            std::cerr << "Color profile ownership failed.\n";
            return 3;
        }
        if (!preserves_constructor_color_profile_optional_states()) {
            std::cerr << "Constructor color profile optional states failed.\n";
            return 10;
        }
        if (!constructor_profile_copies_outlive_the_source()) {
            std::cerr << "Constructor color profile copy lifetime or independence failed.\n";
            return 11;
        }
        if (!rejects_with_original_error_order()) {
            std::cerr << "Orientation error ordering failed.\n";
            return 4;
        }
        if (!verifies_bgra_reference_bytes()) {
            std::cerr << "BGRA reference bytes or source preservation failed.\n";
            return 6;
        }
        if (!verifies_rounding_against_mathematical_reference()) {
            std::cerr << "BGRA quantization or premultiplication rounding failed.\n";
            return 7;
        }
        if (!verifies_unaligned_u16_reads()) {
            std::cerr << "Unaligned host-order 16-bit sample reads failed.\n";
            return 8;
        }
        if (!rejects_channel_rows_without_mutation()) {
            std::cerr << "Channel access row errors or source preservation failed.\n";
            return 9;
        }
    } catch (const std::exception &exception) {
        std::cerr << exception.what() << '\n';
        return 5;
    }
    return 0;
}
