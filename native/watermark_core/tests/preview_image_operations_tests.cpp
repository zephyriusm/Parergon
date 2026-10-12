#include <algorithm>
#include <array>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <iostream>
#include <stdexcept>
#include <string_view>
#include <utility>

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
using watermark::renderer::detail::copy_color_profile;
using watermark::renderer::detail::orient_source;
using watermark::renderer::detail::read_channel;
using watermark::renderer::detail::write_channel;

constexpr std::array<PixelFormat, 4> k_formats {
    PixelFormat::Rgb8, PixelFormat::Rgba8, PixelFormat::Rgb16, PixelFormat::Rgba16,
};

struct OrientationReference {
    std::uint32_t orientation;
    std::size_t width;
    std::size_t height;
    std::array<std::size_t, 6> source_pixels;
};

// The source is A B C / D E F. These explicit row-major permutations are
// independent of the production coordinate calculations.
constexpr std::array<OrientationReference, 8> k_orientations {{
    { PREVIEW_IMAGE_ORIENTATION_NORMAL, 3, 2, { 0, 1, 2, 3, 4, 5 } },
    { PREVIEW_IMAGE_ORIENTATION_FLIP_HORIZONTAL, 3, 2, { 2, 1, 0, 5, 4, 3 } },
    { PREVIEW_IMAGE_ORIENTATION_ROTATE_180, 3, 2, { 5, 4, 3, 2, 1, 0 } },
    { PREVIEW_IMAGE_ORIENTATION_FLIP_VERTICAL, 3, 2, { 3, 4, 5, 0, 1, 2 } },
    { PREVIEW_IMAGE_ORIENTATION_TRANSPOSE, 2, 3, { 0, 3, 1, 4, 2, 5 } },
    { PREVIEW_IMAGE_ORIENTATION_ROTATE_90_CLOCKWISE, 2, 3, { 3, 0, 4, 1, 5, 2 } },
    { PREVIEW_IMAGE_ORIENTATION_TRANSVERSE, 2, 3, { 5, 2, 4, 1, 3, 0 } },
    { PREVIEW_IMAGE_ORIENTATION_ROTATE_90_COUNTERCLOCKWISE, 2, 3, { 2, 5, 1, 4, 0, 3 } },
}};

struct ErrorMessages {
    const char* source;
    const char* orientation;
};

constexpr std::array<ErrorMessages, 2> k_error_messages {{
    { "Preview proxy source pixels are invalid.", "Preview image orientation is invalid." },
    { "Thumbnail source pixels are invalid.", "Thumbnail image orientation is invalid." },
}};

[[nodiscard]] std::uint16_t reference_sample(
    std::size_t pixel,
    std::size_t channel,
    std::uint8_t bits_per_channel) {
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

[[nodiscard]] PixelBuffer make_source_pixels(PixelFormat format, std::size_t padding) {
    const auto info = watermark::core::get_pixel_format_info(format);
    PixelBuffer pixels(3, 2, format, 3U * info.bytes_per_pixel + padding);
    for (std::size_t y = 0; y < 2; ++y) {
        auto row = pixels.row(y);
        std::fill(row.begin(), row.end(), std::byte { 0xCD });
        for (std::size_t x = 0; x < 3; ++x) {
            for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                const auto sample = reference_sample(y * 3U + x, channel, info.bits_per_channel);
                const auto offset = x * info.bytes_per_pixel + channel * (info.bits_per_channel / 8U);
                if (info.bits_per_channel == 8) {
                    row[offset] = std::byte { static_cast<std::uint8_t>(sample) };
                } else {
                    std::memcpy(row.data() + offset, &sample, sizeof(sample));
                }
            }
        }
    }
    return pixels;
}

[[nodiscard]] bool verifies_orientation_reference_matrix() {
    for (const auto format : k_formats) {
        for (const auto padding : { 0U, 5U }) {
            for (const auto& reference : k_orientations) {
                auto pixels = make_source_pixels(format, padding);
                const auto bytes_per_pixel = pixels.format_info().bytes_per_pixel;
                const auto source_stride = pixels.row_stride();
                std::array<std::array<std::byte, 8>, 6> expected_pixels {};
                for (std::size_t pixel = 0; pixel < expected_pixels.size(); ++pixel) {
                    std::memcpy(expected_pixels[pixel].data(),
                        pixels.row(pixel / 3U).data() + (pixel % 3U) * bytes_per_pixel,
                        bytes_per_pixel);
                }
                DecodedImage source(std::move(pixels), ImageFormat::Png,
                    ColorProfile { .icc_data = { std::byte { 0x00 }, std::byte { 0x81 }, std::byte { 0xFE } } },
                    MetadataBundle { .blocks = {
                        MetadataBlock { .kind = MetadataBlockKind::Xmp, .data = { std::byte { 0x23 } } },
                    } });
                const auto* source_data = source.pixels().row(0).data();
                const auto* source_profile_data = source.color_profile()->icc_data.data();
                auto oriented = orient_source(std::move(source), reference.orientation,
                    k_error_messages[0].source, k_error_messages[0].orientation);
                const auto& output = oriented.pixels();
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
                        if (!std::all_of(row.begin() + output.tight_row_stride(), row.end(),
                                [](std::byte value) { return value == std::byte { 0xCD }; })) {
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
                            expected_pixels[reference.source_pixels[pixel]].data(), bytes_per_pixel) != 0) {
                        return false;
                    }
                }
            }
        }
    }
    return true;
}

[[nodiscard]] bool verifies_channel_access_and_padding() {
    for (const auto format : k_formats) {
        auto pixels = make_source_pixels(format, 5);
        const auto info = pixels.format_info();
        for (std::size_t y = 0; y < pixels.height(); ++y) {
            for (std::size_t x = 0; x < pixels.width(); ++x) {
                for (std::size_t channel = 0; channel < info.channel_count; ++channel) {
                    if (read_channel(pixels, x, y, channel)
                        != reference_sample(y * 3U + x, channel, info.bits_per_channel)) {
                        return false;
                    }
                    write_channel(pixels, x, y, channel, 0xAB34);
                    const auto row = pixels.row(y);
                    const auto offset = x * info.bytes_per_pixel + channel * (info.bits_per_channel / 8U);
                    if (info.bits_per_channel == 8) {
                        if (row[offset] != std::byte { 0x34 }) {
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
            if (!std::all_of(row.begin() + pixels.tight_row_stride(), row.end(),
                    [](std::byte value) { return value == std::byte { 0xCD }; })) {
                return false;
            }
        }
    }
    return true;
}

[[nodiscard]] bool copies_owned_color_profile_bytes() {
    DecodedImage no_profile(make_source_pixels(PixelFormat::Rgb8, 0), ImageFormat::Jpeg);
    if (copy_color_profile(no_profile).has_value()) {
        return false;
    }
    DecodedImage source(make_source_pixels(PixelFormat::Rgb8, 0), ImageFormat::Jpeg,
        ColorProfile { .icc_data = { std::byte { 0x17 }, std::byte { 0xE8 } } });
    auto copied = copy_color_profile(source);
    if (!copied.has_value() || copied->icc_data != source.color_profile()->icc_data
        || copied->icc_data.data() == source.color_profile()->icc_data.data()) {
        return false;
    }
    copied->icc_data[0] = std::byte { 0xFF };
    return source.color_profile()->icc_data[0] == std::byte { 0x17 };
}

[[nodiscard]] DecodedImage make_moved_from_source() {
    DecodedImage source(make_source_pixels(PixelFormat::Rgb8, 0), ImageFormat::Png);
    // Empty storage is reachable after a move, while direct construction with
    // an empty PixelBuffer is rejected by DecodedImage's constructor.
    auto owner = std::move(source);
    static_cast<void>(owner);
    return source;
}

[[nodiscard]] bool rejects_with_original_error_order() {
    for (const auto& messages : k_error_messages) {
        auto empty = orient_source(make_moved_from_source(),
            PREVIEW_IMAGE_ORIENTATION_NORMAL, messages.source, messages.orientation);
        if (!empty.pixels().is_empty()) {
            return false;
        }
        for (const auto orientation : { 0U, 9U }) {
            for (const auto valid_source : { false, true }) {
                try {
                    auto result = orient_source(valid_source
                        ? DecodedImage(make_source_pixels(PixelFormat::Rgb8, 0), ImageFormat::Png)
                        : make_moved_from_source(),
                        orientation, messages.source, messages.orientation);
                    static_cast<void>(result);
                    return false;
                } catch (const std::invalid_argument& exception) {
                    if (std::string_view(exception.what()) != (valid_source ? messages.orientation : messages.source)) {
                        return false;
                    }
                }
            }
        }
    }
    return true;
}

}  // namespace

int main() {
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
        if (!rejects_with_original_error_order()) {
            std::cerr << "Orientation error ordering failed.\n";
            return 4;
        }
    } catch (const std::exception& exception) {
        std::cerr << exception.what() << '\n';
        return 5;
    }
    return 0;
}
