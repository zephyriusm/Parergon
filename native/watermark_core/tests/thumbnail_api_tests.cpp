#include <algorithm>
#include <array>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <string>
#include <vector>

#include "watermark_core/decoded_image.h"
#include "watermark_core/jpeg_encoder.h"
#include "watermark_renderer/thumbnail_api.h"

namespace {

[[nodiscard]] std::vector<std::uint8_t>
encode_solid_jpeg(std::size_t width, std::size_t height, std::array<std::uint8_t, 3> rgb)
{
    watermark::core::PixelBuffer pixels(width, height, watermark::core::PixelFormat::Rgb8);
    for (std::size_t y = 0; y < height; ++y) {
        auto row = pixels.row(y);
        for (std::size_t x = 0; x < width; ++x) {
            row[x * 3 + 0] = static_cast<std::byte>(rgb[0]);
            row[x * 3 + 1] = static_cast<std::byte>(rgb[1]);
            row[x * 3 + 2] = static_cast<std::byte>(rgb[2]);
        }
    }
    watermark::core::DecodedImage image(
        std::move(pixels), watermark::core::ImageFormat::Jpeg, std::nullopt);
    watermark::core::JpegEncoder encoder;
    const auto encoded = encoder.encode(image, watermark::core::JpegEncodeOptions{.quality = 95});
    if (!encoded.succeeded()) {
        return {};
    }
    std::vector<std::uint8_t> bytes(encoded.value().data.size());
    std::memcpy(bytes.data(), encoded.value().data.data(), bytes.size());
    return bytes;
}

[[nodiscard]] std::vector<std::uint8_t>
build_jpeg_with_ifd1_thumbnail(const std::vector<std::uint8_t> &primary_jpeg,
                               const std::vector<std::uint8_t> &ifd1_jpeg)
{
    // Build a minimal little-endian TIFF with IFD0 (0 entries -> next IFD1) + IFD1 (2 entries:
    // 0x0201 JPEGInterchangeFormat, 0x0202 JPEGInterchangeFormatLength) + embedded JPEG bytes.
    std::vector<std::uint8_t> tiff;
    const auto                append_u16 = [&](std::uint16_t v) {
        tiff.push_back(static_cast<std::uint8_t>(v & 0xFFU));
        tiff.push_back(static_cast<std::uint8_t>((v >> 8U) & 0xFFU));
    };
    const auto append_u32 = [&](std::uint32_t v) {
        tiff.push_back(static_cast<std::uint8_t>(v & 0xFFU));
        tiff.push_back(static_cast<std::uint8_t>((v >> 8U) & 0xFFU));
        tiff.push_back(static_cast<std::uint8_t>((v >> 16U) & 0xFFU));
        tiff.push_back(static_cast<std::uint8_t>((v >> 24U) & 0xFFU));
    };

    // TIFF header (8 bytes): "II", 42, offset to IFD0 = 8
    tiff.push_back('I');
    tiff.push_back('I');
    append_u16(42U);
    append_u32(8U);

    // IFD0 at offset 8 (6 bytes): entry count = 0, next IFD offset = 14
    append_u16(0U);
    append_u32(14U);

    // IFD1 at offset 14 (2 + 2*12 + 4 = 30 bytes): thumbnail starts at offset 44
    const std::uint32_t thumb_offset = 44U;
    append_u16(2U);
    // Tag 0x0201 (offset), LONG (4), count 1, value = thumb_offset
    append_u16(0x0201U);
    append_u16(4U);
    append_u32(1U);
    append_u32(thumb_offset);
    // Tag 0x0202 (length), LONG (4), count 1, value = ifd1_jpeg.size()
    append_u16(0x0202U);
    append_u16(4U);
    append_u32(1U);
    append_u32(static_cast<std::uint32_t>(ifd1_jpeg.size()));
    // Next IFD = 0
    append_u32(0U);

    tiff.insert(tiff.end(), ifd1_jpeg.begin(), ifd1_jpeg.end());

    // Build APP1 Exif segment: 0xFF 0xE1 [len_be] "Exif\0\0" [tiff]
    const std::size_t segment_length = 2U + 6U + tiff.size();
    if (segment_length > 65535U || primary_jpeg.size() < 2U) {
        return {};
    }

    std::vector<std::uint8_t> combined;
    combined.reserve(primary_jpeg.size() + segment_length + 2U);
    combined.push_back(primary_jpeg[0]);
    combined.push_back(primary_jpeg[1]);
    combined.push_back(0xFFU);
    combined.push_back(0xE1U);
    combined.push_back(static_cast<std::uint8_t>((segment_length >> 8U) & 0xFFU));
    combined.push_back(static_cast<std::uint8_t>(segment_length & 0xFFU));
    const char exif_header[6] = {'E', 'x', 'i', 'f', '\0', '\0'};
    combined.insert(combined.end(), exif_header, exif_header + 6);
    combined.insert(combined.end(), tiff.begin(), tiff.end());
    combined.insert(combined.end(), primary_jpeg.begin() + 2, primary_jpeg.end());
    return combined;
}

[[nodiscard]] bool falls_back_to_primary_jpeg_when_ifd1_aspect_mismatches_or_is_transposed()
{
    const auto primary_red      = encode_solid_jpeg(300, 200, {230, 20, 20}); // 3:2 red
    const auto matching_green   = encode_solid_jpeg(300, 200, {20, 230, 20}); // 3:2 green
    const auto letterbox_blue   = encode_solid_jpeg(320, 240, {20, 20, 230}); // 4:3 blue
    const auto transposed_blue  = encode_solid_jpeg(200, 300, {20, 20, 230}); // 2:3 blue
    if (primary_red.empty() || matching_green.empty() || letterbox_blue.empty()
        || transposed_blue.empty()) {
        return false;
    }

    const auto temp_dir = std::filesystem::temp_directory_path();
    const auto run_case = [&](const std::string               &filename,
                              const std::vector<std::uint8_t> &embedded,
                              bool                             expect_embedded_green) {
        const auto bytes = build_jpeg_with_ifd1_thumbnail(primary_red, embedded);
        if (bytes.empty()) {
            return false;
        }
        const auto file_path = temp_dir / filename;
        {
            std::ofstream out(file_path, std::ios::binary | std::ios::trunc);
            out.write(reinterpret_cast<const char *>(bytes.data()),
                      static_cast<std::streamsize>(bytes.size()));
            if (!out) {
                return false;
            }
        }
        const auto                   path_utf8 = file_path.u8string();
        const NativeThumbnailRequest request{
            .source_image_format = PREVIEW_SOURCE_IMAGE_FORMAT_JPEG,
            .orientation         = PREVIEW_IMAGE_ORIENTATION_NORMAL,
            .color_configuration = PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB,
            .target_long_edge    = 120U,
            .source_path_utf8    = reinterpret_cast<const std::uint8_t *>(path_utf8.data()),
            .source_path_size    = path_utf8.size(),
        };
        NativePreviewFrame frame{};
        const auto         status = create_thumbnail_frame_from_file(&request, &frame);
        std::error_code    ec;
        std::filesystem::remove(file_path, ec);
        if (status != PREVIEW_FRAME_STATUS_SUCCESS || frame.data == nullptr) {
            release_preview_frame(frame.frame_handle);
            return false;
        }
        // Center pixel in BGRA8
        const auto  cx     = frame.width / 2U;
        const auto  cy     = frame.height / 2U;
        const auto *px     = frame.data + cy * frame.row_stride + cx * 4U;
        const auto  b      = px[0];
        const auto  g      = px[1];
        const auto  r      = px[2];
        const bool  is_3x2 = frame.width == 120U && frame.height == 80U;
        const bool  color_ok =
            expect_embedded_green ? (g > 180U && r < 80U && b < 80U)
                                  : (r > 180U && g < 80U && b < 80U);
        release_preview_frame(frame.frame_handle);
        return is_3x2 && color_ok;
    };

    return run_case("parergon_thumb_ifd1_match.jpg", matching_green, true)
           && run_case("parergon_thumb_ifd1_letterbox.jpg", letterbox_blue, false)
           && run_case("parergon_thumb_ifd1_transposed.jpg", transposed_blue, false);
}

[[nodiscard]] bool creates_source_thumbnail(const std::filesystem::path &source_path,
                                            std::uint32_t                source_format,
                                            std::uint32_t                orientation,
                                            std::uint32_t                target_long_edge)
{
    const auto                   source_path_utf8 = source_path.u8string();
    const NativeThumbnailRequest request{
        .source_image_format = source_format,
        .orientation         = orientation,
        .color_configuration = PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB,
        .target_long_edge    = target_long_edge,
        .source_path_utf8    = reinterpret_cast<const std::uint8_t *>(source_path_utf8.data()),
        .source_path_size    = source_path_utf8.size(),
    };

    NativePreviewFrame frame{};
    const auto         status    = create_thumbnail_frame_from_file(&request, &frame);
    const auto         succeeded = status == PREVIEW_FRAME_STATUS_SUCCESS && frame.width > 0U
                           && frame.height > 0U
                           && std::max(frame.width, frame.height) <= target_long_edge
                           && frame.pixel_format == PREVIEW_PIXEL_FORMAT_BGRA8
                           && frame.alpha_mode == PREVIEW_ALPHA_MODE_PREMULTIPLIED
                           && frame.row_stride == static_cast<std::uint64_t>(frame.width) * 4U
                           && frame.data_size == frame.row_stride * frame.height
                           && frame.data != nullptr && frame.frame_handle != nullptr
                           && validate_preview_frame(&frame) == PREVIEW_FRAME_STATUS_SUCCESS;
    release_preview_frame(frame.frame_handle);
    return succeeded;
}

[[nodiscard]] bool rejects_thumbnail_preview_state_and_invalid_input()
{
    NativePreviewFrame frame{};
    if (create_thumbnail_frame_from_file(nullptr, &frame) != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
        || create_thumbnail_frame_from_file(nullptr, nullptr)
               != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT) {
        return false;
    }

    const std::uint8_t           path[] = {'x'};
    const NativeThumbnailRequest invalid_request{
        .source_image_format = PREVIEW_SOURCE_IMAGE_FORMAT_JPEG,
        .orientation         = PREVIEW_IMAGE_ORIENTATION_NORMAL,
        .color_configuration = PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB,
        .target_long_edge    = 0U,
        .source_path_utf8    = path,
        .source_path_size    = 1U,
    };
    return create_thumbnail_frame_from_file(&invalid_request, &frame)
           == PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
}

} // namespace

int main()
{
    const auto project_root =
        std::filesystem::path(__FILE__).parent_path().parent_path().parent_path().parent_path();
    if (!creates_source_thumbnail(project_root / "tests/TestsPhotos/DSC_0411-3.jpg",
                                  PREVIEW_SOURCE_IMAGE_FORMAT_JPEG,
                                  PREVIEW_IMAGE_ORIENTATION_NORMAL,
                                  64U)) {
        return 1;
    }
    if (!creates_source_thumbnail(
            project_root / "tests/Parergon.TemplateContractTests/Fixtures/raster-logos/apple.png",
            PREVIEW_SOURCE_IMAGE_FORMAT_PNG,
            PREVIEW_IMAGE_ORIENTATION_ROTATE_90_CLOCKWISE,
            128U)) {
        return 2;
    }
    if (!falls_back_to_primary_jpeg_when_ifd1_aspect_mismatches_or_is_transposed()) {
        return 4;
    }
    return rejects_thumbnail_preview_state_and_invalid_input() ? 0 : 3;
}
