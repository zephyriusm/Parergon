#include <algorithm>
#include <cstdint>
#include <filesystem>
#include <string>

#include "watermark_renderer/thumbnail_api.h"

namespace {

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
    return rejects_thumbnail_preview_state_and_invalid_input() ? 0 : 3;
}
