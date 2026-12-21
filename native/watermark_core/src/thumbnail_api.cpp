#include "watermark_renderer/thumbnail_api.h"

#include <algorithm>
#include <array>
#include <chrono>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <limits>
#include <memory>
#include <optional>
#include <span>
#include <stdexcept>
#include <string>
#include <utility>
#include <vector>

#include "preview_frame_owner.h"
#include "preview_image_operations.h"
#include "watermark_core/color_management.h"
#include "watermark_core/diagnostics.h"
#include "watermark_core/jpeg_decoder.h"
#include "watermark_core/png_decoder.h"

namespace {

namespace diag = watermark::core::diag;

using watermark::renderer::detail::pack_bgra8_premultiplied;
using watermark::renderer::detail::PreviewFrameOwner;
using watermark::renderer::detail::read_channel;
using watermark::renderer::detail::write_channel;

[[nodiscard]] bool
try_multiply(std::uint64_t left, std::uint64_t right, std::uint64_t *output) noexcept
{
    if (left != 0U && right > std::numeric_limits<std::uint64_t>::max() / left) {
        return false;
    }

    *output = left * right;
    return true;
}

[[nodiscard]] bool fits_size_t(std::uint64_t value) noexcept
{
    return value <= static_cast<std::uint64_t>(std::numeric_limits<std::size_t>::max());
}

[[nodiscard]] bool is_valid_orientation(std::uint32_t orientation) noexcept
{
    return orientation >= PREVIEW_IMAGE_ORIENTATION_NORMAL
           && orientation <= PREVIEW_IMAGE_ORIENTATION_ROTATE_90_COUNTERCLOCKWISE;
}

[[nodiscard]] bool is_valid_source_format(std::uint32_t format) noexcept
{
    return format == PREVIEW_SOURCE_IMAGE_FORMAT_JPEG || format == PREVIEW_SOURCE_IMAGE_FORMAT_PNG;
}

[[nodiscard]] bool is_valid_color_configuration(std::uint32_t configuration) noexcept
{
    return configuration == PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB;
}

[[nodiscard]] watermark::core::DecodedImage orient_source(watermark::core::DecodedImage source,
                                                          std::uint32_t                 orientation)
{
    return watermark::renderer::detail::orient_source(std::move(source),
                                                      orientation,
                                                      "Thumbnail source pixels are invalid.",
                                                      "Thumbnail image orientation is invalid.");
}

[[nodiscard]] std::pair<std::size_t, std::size_t>
resolve_target_size(const watermark::core::PixelBuffer &source, std::uint32_t target_long_edge)
{
    if (source.width() == 0U || source.height() == 0U || target_long_edge == 0U) {
        throw std::invalid_argument("Thumbnail dimensions must be positive.");
    }

    const auto source_long_edge = std::max(source.width(), source.height());
    if (target_long_edge >= source_long_edge) {
        return {source.width(), source.height()};
    }

    std::uint64_t width_product  = 0;
    std::uint64_t height_product = 0;
    if (!try_multiply(source.width(), target_long_edge, &width_product)
        || !try_multiply(source.height(), target_long_edge, &height_product)
        || width_product > std::numeric_limits<std::size_t>::max() - source_long_edge / 2U
        || height_product > std::numeric_limits<std::size_t>::max() - source_long_edge / 2U) {
        throw std::overflow_error("Thumbnail dimensions overflow the native address space.");
    }

    return {
        std::max<std::size_t>(
            1U,
            static_cast<std::size_t>((width_product + source_long_edge / 2U) / source_long_edge)),
        std::max<std::size_t>(
            1U,
            static_cast<std::size_t>((height_product + source_long_edge / 2U) / source_long_edge)),
    };
}

[[nodiscard]] watermark::core::DecodedImage
resize_source(const watermark::core::DecodedImage &source,
              std::size_t                          target_width,
              std::size_t                          target_height)
{
    const auto &pixels = source.pixels();
    const auto  format = pixels.format_info();
    if (pixels.is_empty() || target_width == 0U || target_height == 0U
        || (format.channel_count != 3U && format.channel_count != 4U)
        || (format.bits_per_channel != 8U && format.bits_per_channel != 16U)) {
        throw std::invalid_argument("Thumbnail resize requires RGB/RGBA 8/16-bit pixels.");
    }

    watermark::core::PixelBuffer target(target_width, target_height, pixels.format());
    const auto                   max_sample = format.bits_per_channel == 8U ? 255.0 : 65535.0;
    for (std::size_t y = 0; y < target_height; ++y) {
        const auto source_y =
            (static_cast<double>(y) + 0.5) * pixels.height() / target_height - 0.5;
        const auto y0_unclamped = static_cast<std::int64_t>(std::floor(source_y));
        const auto y0           = static_cast<std::size_t>(std::clamp<std::int64_t>(
            y0_unclamped, 0, static_cast<std::int64_t>(pixels.height() - 1U)));
        const auto y1           = std::min(y0 + 1U, pixels.height() - 1U);
        const auto y_weight     = source_y - y0_unclamped;
        for (std::size_t x = 0; x < target_width; ++x) {
            const auto source_x =
                (static_cast<double>(x) + 0.5) * pixels.width() / target_width - 0.5;
            const auto x0_unclamped = static_cast<std::int64_t>(std::floor(source_x));
            const auto x0           = static_cast<std::size_t>(std::clamp<std::int64_t>(
                x0_unclamped, 0, static_cast<std::int64_t>(pixels.width() - 1U)));
            const auto x1           = std::min(x0 + 1U, pixels.width() - 1U);
            const auto x_weight     = source_x - x0_unclamped;
            const auto sample       = [&](std::size_t channel) {
                const auto top = static_cast<double>(read_channel(pixels, x0, y0, channel))
                                 + (static_cast<double>(read_channel(pixels, x1, y0, channel))
                                    - read_channel(pixels, x0, y0, channel))
                                       * x_weight;
                const auto bottom = static_cast<double>(read_channel(pixels, x0, y1, channel))
                                    + (static_cast<double>(read_channel(pixels, x1, y1, channel))
                                       - read_channel(pixels, x0, y1, channel))
                                          * x_weight;
                return top + (bottom - top) * y_weight;
            };
            for (std::size_t channel = 0; channel < format.channel_count; ++channel) {
                write_channel(target,
                              x,
                              y,
                              channel,
                              static_cast<std::uint16_t>(
                                  std::lround(std::clamp(sample(channel), 0.0, max_sample))));
            }
        }
    }

    return watermark::core::DecodedImage(
        std::move(target), source.source_format(), source.color_profile());
}

[[nodiscard]] std::uint16_t
read_u16(std::span<const std::uint8_t> bytes, std::size_t offset, bool little_endian)
{
    if (offset > bytes.size() || bytes.size() - offset < 2U) {
        throw std::invalid_argument("Embedded EXIF thumbnail has an invalid TIFF offset.");
    }

    return little_endian ? static_cast<std::uint16_t>(bytes[offset])
                               | static_cast<std::uint16_t>(bytes[offset + 1U]) << 8U
                         : static_cast<std::uint16_t>(bytes[offset]) << 8U
                               | static_cast<std::uint16_t>(bytes[offset + 1U]);
}

[[nodiscard]] std::uint32_t
read_u32(std::span<const std::uint8_t> bytes, std::size_t offset, bool little_endian)
{
    if (offset > bytes.size() || bytes.size() - offset < 4U) {
        throw std::invalid_argument("Embedded EXIF thumbnail has an invalid TIFF offset.");
    }

    if (little_endian) {
        return static_cast<std::uint32_t>(bytes[offset])
               | static_cast<std::uint32_t>(bytes[offset + 1U]) << 8U
               | static_cast<std::uint32_t>(bytes[offset + 2U]) << 16U
               | static_cast<std::uint32_t>(bytes[offset + 3U]) << 24U;
    }

    return static_cast<std::uint32_t>(bytes[offset]) << 24U
           | static_cast<std::uint32_t>(bytes[offset + 1U]) << 16U
           | static_cast<std::uint32_t>(bytes[offset + 2U]) << 8U
           | static_cast<std::uint32_t>(bytes[offset + 3U]);
}

[[nodiscard]] std::optional<std::vector<std::uint8_t>>
extract_ifd1_thumbnail(std::span<const std::uint8_t> tiff)
{
    if (tiff.size() < 8U) {
        return std::nullopt;
    }

    const auto little_endian = tiff[0] == 'I' && tiff[1] == 'I';
    if ((!little_endian && !(tiff[0] == 'M' && tiff[1] == 'M'))
        || read_u16(tiff, 2U, little_endian) != 42U) {
        return std::nullopt;
    }

    const auto ifd0 = read_u32(tiff, 4U, little_endian);
    if (ifd0 > tiff.size()) {
        return std::nullopt;
    }

    const auto ifd0_entries = read_u16(tiff, ifd0, little_endian);
    const auto ifd1_offset_location =
        static_cast<std::uint64_t>(ifd0) + 2U + static_cast<std::uint64_t>(ifd0_entries) * 12U;
    if (!fits_size_t(ifd1_offset_location) || ifd1_offset_location > tiff.size()
        || tiff.size() - ifd1_offset_location < 4U) {
        return std::nullopt;
    }

    const auto ifd1 = read_u32(tiff, static_cast<std::size_t>(ifd1_offset_location), little_endian);
    if (ifd1 == 0U || ifd1 > tiff.size()) {
        return std::nullopt;
    }

    const auto entry_count   = read_u16(tiff, ifd1, little_endian);
    const auto entries_start = static_cast<std::uint64_t>(ifd1) + 2U;
    if (!fits_size_t(entries_start) || entries_start > tiff.size()
        || static_cast<std::uint64_t>(tiff.size() - entries_start)
               < static_cast<std::uint64_t>(entry_count) * 12U) {
        return std::nullopt;
    }

    std::optional<std::uint32_t> jpeg_offset;
    std::optional<std::uint32_t> jpeg_length;
    for (std::uint16_t index = 0; index < entry_count; ++index) {
        const auto entry =
            static_cast<std::size_t>(entries_start) + static_cast<std::size_t>(index) * 12U;
        const auto tag   = read_u16(tiff, entry, little_endian);
        const auto type  = read_u16(tiff, entry + 2U, little_endian);
        const auto count = read_u32(tiff, entry + 4U, little_endian);
        if (count != 1U) {
            continue;
        }

        const auto value = type == 3U ? read_u16(tiff, entry + 8U, little_endian)
                                      : read_u32(tiff, entry + 8U, little_endian);
        if (tag == 0x0201U) {
            jpeg_offset = value;
        } else if (tag == 0x0202U) {
            jpeg_length = value;
        }
    }

    if (!jpeg_offset.has_value() || !jpeg_length.has_value() || *jpeg_length < 4U
        || *jpeg_offset > tiff.size() || *jpeg_length > tiff.size() - *jpeg_offset) {
        return std::nullopt;
    }

    const auto first  = tiff[*jpeg_offset];
    const auto second = tiff[*jpeg_offset + 1U];
    if (first != 0xFFU || second != 0xD8U) {
        return std::nullopt;
    }

    return std::vector<std::uint8_t>(
        tiff.begin() + static_cast<std::ptrdiff_t>(*jpeg_offset),
        tiff.begin() + static_cast<std::ptrdiff_t>(*jpeg_offset + *jpeg_length));
}

struct EmbeddedThumbnailInfo {
    std::vector<std::uint8_t> jpeg_bytes;
    std::uint32_t             primary_sof_width  = 0U;
    std::uint32_t             primary_sof_height = 0U;
};

[[nodiscard]] bool is_jpeg_sof_marker(std::uint8_t marker) noexcept
{
    return marker >= 0xC0U && marker <= 0xCFU && marker != 0xC4U && marker != 0xC8U
           && marker != 0xCCU;
}

[[nodiscard]] std::optional<EmbeddedThumbnailInfo>
try_extract_embedded_thumbnail(const std::filesystem::path &path)
{
    std::ifstream input(path, std::ios::binary);
    if (!input) {
        return std::nullopt;
    }

    std::array<std::uint8_t, 2> signature{};
    input.read(reinterpret_cast<char *>(signature.data()), signature.size());
    if (input.gcount() != static_cast<std::streamsize>(signature.size()) || signature[0] != 0xFFU
        || signature[1] != 0xD8U) {
        return std::nullopt;
    }

    std::optional<std::vector<std::uint8_t>> thumbnail;
    std::uint32_t                            primary_sof_width  = 0U;
    std::uint32_t                            primary_sof_height = 0U;

    while (input) {
        std::uint8_t prefix = 0;
        do {
            input.read(reinterpret_cast<char *>(&prefix), 1);
            if (!input) {
                return std::nullopt;
            }
        } while (prefix != 0xFFU);

        std::uint8_t marker = 0;
        do {
            input.read(reinterpret_cast<char *>(&marker), 1);
            if (!input) {
                return std::nullopt;
            }
        } while (marker == 0xFFU);

        if (marker == 0xDAU || marker == 0xD9U) {
            break;
        }
        if (marker == 0x01U || (marker >= 0xD0U && marker <= 0xD7U)) {
            continue;
        }

        std::array<std::uint8_t, 2> length_bytes{};
        input.read(reinterpret_cast<char *>(length_bytes.data()), length_bytes.size());
        const auto length = static_cast<std::uint16_t>(length_bytes[0]) << 8U | length_bytes[1];
        if (!input || length < 2U) {
            return std::nullopt;
        }

        std::vector<std::uint8_t> segment(length - 2U);
        input.read(reinterpret_cast<char *>(segment.data()),
                   static_cast<std::streamsize>(segment.size()));
        if (!input) {
            return std::nullopt;
        }

        if (!thumbnail.has_value() && marker == 0xE1U && segment.size() >= 14U
            && std::memcmp(segment.data(), "Exif\0\0", 6U) == 0) {
            try {
                thumbnail =
                    extract_ifd1_thumbnail(std::span<const std::uint8_t>(segment).subspan(6U));
            } catch (const std::invalid_argument &) {
                // A malformed optional thumbnail never prevents the main JPEG fallback.
            }
        } else if (primary_sof_width == 0U && is_jpeg_sof_marker(marker) && segment.size() >= 5U) {
            const auto sof_height =
                static_cast<std::uint32_t>((static_cast<std::uint16_t>(segment[1]) << 8U)
                                           | static_cast<std::uint16_t>(segment[2]));
            const auto sof_width =
                static_cast<std::uint32_t>((static_cast<std::uint16_t>(segment[3]) << 8U)
                                           | static_cast<std::uint16_t>(segment[4]));
            if (sof_width > 0U && sof_height > 0U) {
                primary_sof_width  = sof_width;
                primary_sof_height = sof_height;
            }
        }

        if (thumbnail.has_value() && primary_sof_width > 0U && primary_sof_height > 0U) {
            return EmbeddedThumbnailInfo{
                .jpeg_bytes         = std::move(*thumbnail),
                .primary_sof_width  = primary_sof_width,
                .primary_sof_height = primary_sof_height,
            };
        }
    }

    return std::nullopt;
}

[[nodiscard]] std::optional<watermark::core::ColorProfile>
try_extract_primary_jpeg_color_profile(const std::filesystem::path &path)
{
    struct IccChunk {
        std::uint8_t              sequence = 0U;
        std::uint8_t              count    = 0U;
        std::vector<std::uint8_t> bytes;
    };

    std::ifstream input(path, std::ios::binary);
    if (!input) {
        return std::nullopt;
    }

    std::array<std::uint8_t, 2> signature{};
    input.read(reinterpret_cast<char *>(signature.data()), signature.size());
    if (input.gcount() != static_cast<std::streamsize>(signature.size()) || signature[0] != 0xFFU
        || signature[1] != 0xD8U) {
        return std::nullopt;
    }

    std::vector<IccChunk> chunks;
    while (input) {
        std::uint8_t prefix = 0U;
        do {
            input.read(reinterpret_cast<char *>(&prefix), 1);
            if (!input) {
                return std::nullopt;
            }
        } while (prefix != 0xFFU);

        std::uint8_t marker = 0U;
        do {
            input.read(reinterpret_cast<char *>(&marker), 1);
            if (!input) {
                return std::nullopt;
            }
        } while (marker == 0xFFU);

        if (marker == 0xDAU || marker == 0xD9U) {
            break;
        }
        if (marker == 0x01U || (marker >= 0xD0U && marker <= 0xD7U)) {
            continue;
        }

        std::array<std::uint8_t, 2> length_bytes{};
        input.read(reinterpret_cast<char *>(length_bytes.data()), length_bytes.size());
        const auto length = static_cast<std::uint16_t>(length_bytes[0]) << 8U | length_bytes[1];
        if (!input || length < 2U) {
            return std::nullopt;
        }

        std::vector<std::uint8_t> segment(length - 2U);
        input.read(reinterpret_cast<char *>(segment.data()),
                   static_cast<std::streamsize>(segment.size()));
        if (!input) {
            return std::nullopt;
        }

        if (marker == 0xE2U && segment.size() >= 14U
            && std::memcmp(segment.data(), "ICC_PROFILE\0", 12U) == 0 && segment[12] != 0U
            && segment[13] != 0U) {
            chunks.push_back(IccChunk{
                .sequence = segment[12],
                .count    = segment[13],
                .bytes    = std::vector<std::uint8_t>(segment.begin() + 14, segment.end()),
            });
        }
    }

    if (chunks.empty()) {
        return std::nullopt;
    }

    const auto expected_count = chunks.front().count;
    if (chunks.size() != expected_count
        || std::any_of(chunks.begin(), chunks.end(), [expected_count](const IccChunk &chunk) {
               return chunk.count != expected_count || chunk.sequence == 0U
                      || chunk.sequence > expected_count;
           })) {
        return std::nullopt;
    }

    std::sort(chunks.begin(), chunks.end(), [](const IccChunk &left, const IccChunk &right) {
        return left.sequence < right.sequence;
    });
    std::vector<std::byte> profile_bytes;
    for (std::size_t index = 0; index < chunks.size(); ++index) {
        if (chunks[index].sequence != index + 1U) {
            return std::nullopt;
        }

        profile_bytes.insert(profile_bytes.end(),
                             reinterpret_cast<const std::byte *>(chunks[index].bytes.data()),
                             reinterpret_cast<const std::byte *>(chunks[index].bytes.data()
                                                                 + chunks[index].bytes.size()));
    }

    const auto validated = watermark::core::RgbColorProfile::from_icc_bytes(profile_bytes);
    if (!validated.succeeded()) {
        diag::report_warning(
            "Native.Color",
            "Primary JPEG ICC profile is invalid for thumbnail; falling back to sRGB: "
                + validated.error().message);
        return std::nullopt;
    }

    return watermark::core::ColorProfile{.icc_data = std::move(profile_bytes)};
}

[[nodiscard]] watermark::core::ImageResult<watermark::core::DecodedImage>
decode_source(const NativeThumbnailRequest &request, const std::filesystem::path &source_path)
{
    watermark::core::DecodeOptions decode_options;
    decode_options.target_long_edge = request.target_long_edge;
    if (request.source_image_format == PREVIEW_SOURCE_IMAGE_FORMAT_JPEG) {
        watermark::core::JpegDecoder decoder;
        if (const auto embedded = try_extract_embedded_thumbnail(source_path);
            embedded.has_value()) {
            auto decoded = decoder.decode_bytes(
                std::as_bytes(std::span<const std::uint8_t>(embedded->jpeg_bytes)), decode_options);
            if (!decoded.succeeded()) {
                diag::report_warning(
                    "Native.Thumbnail",
                    "Embedded EXIF thumbnail decode failed; falling back to primary JPEG: "
                        + decoded.error().message);
            } else {
                const auto thumb_w = static_cast<double>(decoded.value().pixels().width());
                const auto thumb_h = static_cast<double>(decoded.value().pixels().height());
                const auto sof_w   = static_cast<double>(embedded->primary_sof_width);
                const auto sof_h   = static_cast<double>(embedded->primary_sof_height);
                const bool aspect_matches =
                    thumb_w > 0.0 && thumb_h > 0.0 && sof_w > 0.0 && sof_h > 0.0
                    && (std::abs(thumb_w - sof_w * thumb_h / sof_h) <= 1.0
                        || std::abs(thumb_h - sof_h * thumb_w / sof_w) <= 1.0);
                if (aspect_matches
                    && std::max(decoded.value().pixels().width(), decoded.value().pixels().height())
                           >= request.target_long_edge) {
                    auto embedded_image = std::move(decoded).take_value();
                    if (!embedded_image.color_profile().has_value()) {
                        if (auto primary_profile =
                                try_extract_primary_jpeg_color_profile(source_path);
                            primary_profile.has_value()) {
                            return watermark::core::ImageResult<watermark::core::DecodedImage>::
                                success(watermark::core::DecodedImage(
                                    std::move(embedded_image.pixels()),
                                    embedded_image.source_format(),
                                    std::move(primary_profile)));
                        }
                    }

                    return watermark::core::ImageResult<watermark::core::DecodedImage>::success(
                        std::move(embedded_image));
                }
            }
        }

        return decoder.decode(source_path, decode_options);
    }

    watermark::core::PngDecoder decoder;
    return decoder.decode(source_path, decode_options);
}

[[nodiscard]] bool convert_to_srgb_bgra_premultiplied(const watermark::core::DecodedImage &image,
                                                      std::vector<std::uint8_t>           *output)
{
    if (output == nullptr) {
        return false;
    }

    const auto &source_pixels = image.pixels();
    const auto  format        = source_pixels.format();
    if (source_pixels.is_empty() || source_pixels.width() == 0U || source_pixels.height() == 0U) {
        diag::report_error("Native.Thumbnail", "Thumbnail decoded image has empty pixel storage.");
        return false;
    }

    const watermark::core::PixelBuffer         *srgb_pixels = &source_pixels;
    std::optional<watermark::core::PixelBuffer> converted_pixels;
    if (image.color_profile().has_value()) {
        const auto source_profile = watermark::core::resolve_image_color_profile(image);
        if (!source_profile.succeeded()) {
            diag::report_error("Native.Color", source_profile.error().message);
            return false;
        }
        const auto target_profile = watermark::core::RgbColorProfile::create_srgb();
        if (!target_profile.succeeded()) {
            diag::report_error("Native.Color", target_profile.error().message);
            return false;
        }

        if (source_profile.value().icc_data() != target_profile.value().icc_data()) {
            const auto transform = watermark::core::ColorTransform::create(
                source_profile.value(), target_profile.value(), format);
            if (!transform.succeeded()) {
                diag::report_error("Native.Color", transform.error().message);
                return false;
            }

            converted_pixels.emplace(source_pixels.width(), source_pixels.height(), format);
            const auto applied = transform.value().apply(source_pixels, *converted_pixels);
            if (!applied.succeeded()) {
                diag::report_error("Native.Color", applied.error().message);
                return false;
            }
            srgb_pixels = &*converted_pixels;
        }
    }

    std::uint64_t row_stride = 0;
    std::uint64_t data_size  = 0;
    if (!try_multiply(srgb_pixels->width(), 4U, &row_stride)
        || !try_multiply(row_stride, srgb_pixels->height(), &data_size)
        || !fits_size_t(data_size)) {
        diag::report_error("Native.Thumbnail",
                           "Thumbnail output BGRA buffer size overflows native address limits.");
        return false;
    }

    return pack_bgra8_premultiplied(
        *srgb_pixels, row_stride, static_cast<std::size_t>(data_size), *output);
}

} // namespace

extern "C" int32_t create_thumbnail_frame_from_file(const NativeThumbnailRequest *request,
                                                    NativePreviewFrame           *output) noexcept
{
    diag::clear_last_error();
    if (request == nullptr || output == nullptr) {
        diag::report_error("Native.Thumbnail", "Thumbnail request or output pointer is null.");
        return PREVIEW_FRAME_STATUS_INVALID_ARGUMENT;
    }
    *output = {};
    if (!is_valid_source_format(request->source_image_format)
        || !is_valid_orientation(request->orientation)
        || !is_valid_color_configuration(request->color_configuration)
        || request->target_long_edge == 0U || request->source_path_utf8 == nullptr
        || request->source_path_size == 0U || !fits_size_t(request->source_path_size)) {
        diag::report_error("Native.Thumbnail", "Thumbnail request violates the C ABI contract.");
        return PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
    }

    const auto debug_enabled = diag::is_enabled(diag::LogLevel::Debug);
    const auto started =
        debug_enabled ? std::chrono::steady_clock::now() : std::chrono::steady_clock::time_point{};

    try {
        const auto path_utf8 =
            std::u8string(reinterpret_cast<const char8_t *>(request->source_path_utf8),
                          static_cast<std::size_t>(request->source_path_size));
        auto decoded = decode_source(*request, std::filesystem::path(path_utf8));
        if (!decoded.succeeded()) {
            diag::report_error("Native.Thumbnail", decoded.error().message);
            return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
        }

        auto oriented = orient_source(std::move(decoded).take_value(), request->orientation);
        const auto [width, height] =
            resolve_target_size(oriented.pixels(), request->target_long_edge);
        if (width != oriented.pixels().width() || height != oriented.pixels().height()) {
            oriented = resize_source(oriented, width, height);
        }

        std::vector<std::uint8_t> pixels;
        if (!convert_to_srgb_bgra_premultiplied(oriented, &pixels)) {
            if (diag::last_error().empty()) {
                diag::report_error("Native.Thumbnail",
                                   "Failed to convert thumbnail pixels to premultiplied sRGB BGRA8.");
            }
            return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
        }

        auto          owner      = std::make_unique<PreviewFrameOwner>(std::move(pixels));
        std::uint64_t row_stride = 0;
        std::uint64_t data_size  = 0;
        if (!try_multiply(width, 4U, &row_stride)
            || !try_multiply(row_stride, height, &data_size)) {
            diag::report_error("Native.Thumbnail", "Thumbnail BGRA row stride overflows.");
            return PREVIEW_FRAME_STATUS_OVERFLOW;
        }

        *output = NativePreviewFrame{
            .width        = static_cast<std::uint32_t>(width),
            .height       = static_cast<std::uint32_t>(height),
            .pixel_format = PREVIEW_PIXEL_FORMAT_BGRA8,
            .alpha_mode   = PREVIEW_ALPHA_MODE_PREMULTIPLIED,
            .row_stride   = row_stride,
            .data         = owner->data(),
            .data_size    = data_size,
            .frame_handle = owner.get(),
        };
        static_cast<void>(owner.release());
        if (debug_enabled) {
            const auto elapsed_us = std::chrono::duration_cast<std::chrono::microseconds>(
                                        std::chrono::steady_clock::now() - started)
                                        .count();
            diag::emit(diag::LogLevel::Debug,
                       "Native.Thumbnail",
                       "Thumbnail rendered: " + std::to_string(width) + "x" + std::to_string(height)
                           + " (targetLongEdge=" + std::to_string(request->target_long_edge)
                           + ", elapsed=" + std::to_string(elapsed_us) + "us).");
        }
        return PREVIEW_FRAME_STATUS_SUCCESS;
    } catch (const std::bad_alloc &) {
        diag::report_error("Native.Thumbnail", "Not enough memory to allocate thumbnail pixels.");
        return PREVIEW_FRAME_STATUS_ALLOCATION_FAILED;
    } catch (const std::overflow_error &exception) {
        diag::report_error("Native.Thumbnail", exception.what());
        return PREVIEW_FRAME_STATUS_OVERFLOW;
    } catch (const std::exception &exception) {
        diag::report_error("Native.Thumbnail", exception.what());
        return PREVIEW_FRAME_STATUS_INTERNAL_ERROR;
    }
}
