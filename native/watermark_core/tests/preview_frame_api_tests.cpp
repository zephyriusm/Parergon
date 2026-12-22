#include <array>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <limits>
#include <string>
#include <string_view>
#include <vector>

#include "watermark_renderer/preview_frame_api.h"

namespace {

constexpr std::string_view k_identity_composition = R"json(
{
  "layout": {
    "canvasSize": { "width": 2, "height": 1 },
    "imageBounds": { "x": 0, "y": 0, "width": 2, "height": 1 },
    "frame": {
      "top": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
      "right": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
      "bottom": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null },
      "left": { "type": "none", "bounds": { "x": 0, "y": 0, "width": 0, "height": 0 }, "color": null, "placementId": null }
    },
    "overlays": []
  },
  "infoBarPlacements": []
}
)json";

constexpr std::string_view k_border_composition = R"json(
{
  "layout": {
    "canvasSize": { "width": 3, "height": 3 },
    "imageBounds": { "x": 1, "y": 1, "width": 1, "height": 1 },
    "frame": {
      "top": { "type": "border", "bounds": { "x": 0, "y": 0, "width": 3, "height": 1 }, "color": "#FFFF0000", "placementId": null },
      "right": { "type": "border", "bounds": { "x": 2, "y": 1, "width": 1, "height": 1 }, "color": "#FF00FF00", "placementId": null },
      "bottom": { "type": "border", "bounds": { "x": 0, "y": 2, "width": 3, "height": 1 }, "color": "#FF0000FF", "placementId": null },
      "left": { "type": "border", "bounds": { "x": 0, "y": 1, "width": 1, "height": 1 }, "color": "#FFFFFFFF", "placementId": null }
    },
    "overlays": []
  },
  "infoBarPlacements": []
}
)json";

[[nodiscard]] NativePreviewRenderRequest make_request(std::uint32_t       width,
                                                      std::uint32_t       height,
                                                      std::uint32_t       pixel_format,
                                                      std::uint64_t       row_stride,
                                                      const std::uint8_t *data,
                                                      std::uint64_t       data_size,
                                                      std::string_view    composition)
{
    return NativePreviewRenderRequest{
        .width                 = width,
        .height                = height,
        .pixel_format          = pixel_format,
        .source_image_format   = PREVIEW_SOURCE_IMAGE_FORMAT_PNG,
        .row_stride            = row_stride,
        .data                  = data,
        .data_size             = data_size,
        .icc_profile_data      = nullptr,
        .icc_profile_size      = 0,
        .composition_json_utf8 = reinterpret_cast<const std::uint8_t *>(composition.data()),
        .composition_json_size = composition.size(),
    };
}

[[nodiscard]] std::string make_identity_composition(std::uint32_t width, std::uint32_t height)
{
    const auto width_text  = std::to_string(width);
    const auto height_text = std::to_string(height);
    return "{\"layout\":{\"canvasSize\":{\"width\":" + width_text + ",\"height\":" + height_text
           + "},\"imageBounds\":{\"x\":0,\"y\":0,\"width\":" + width_text
           + ",\"height\":" + height_text
           + "},\"frame\":{\"top\":{\"type\":\"none\",\"bounds\":{\"x\":0,\"y\":0,\"width\":0,"
             "\"height\":0},\"color\":null,\"placementId\":null},\"right\":{\"type\":\"none\","
             "\"bounds\":{\"x\":0,\"y\":0,\"width\":0,\"height\":0},\"color\":null,\"placementId\":"
             "null},\"bottom\":{\"type\":\"none\",\"bounds\":{\"x\":0,\"y\":0,\"width\":0,"
             "\"height\":0},\"color\":null,\"placementId\":null},\"left\":{\"type\":\"none\","
             "\"bounds\":{\"x\":0,\"y\":0,\"width\":0,\"height\":0},\"color\":null,\"placementId\":"
             "null}},\"overlays\":[]},\"infoBarPlacements\":[]}";
}

[[nodiscard]] bool
try_read_png_size(const std::filesystem::path &path, std::uint32_t *width, std::uint32_t *height)
{
    if (width == nullptr || height == nullptr) {
        return false;
    }

    std::array<std::uint8_t, 24> header{};
    std::ifstream                stream(path, std::ios::binary);
    stream.read(reinterpret_cast<char *>(header.data()),
                static_cast<std::streamsize>(header.size()));
    if (!stream || std::memcmp(header.data(), "\x89PNG\r\n\x1a\n", 8) != 0
        || std::memcmp(header.data() + 12, "IHDR", 4) != 0) {
        return false;
    }

    *width = (static_cast<std::uint32_t>(header[16]) << 24U)
             | (static_cast<std::uint32_t>(header[17]) << 16U)
             | (static_cast<std::uint32_t>(header[18]) << 8U) | header[19];
    *height = (static_cast<std::uint32_t>(header[20]) << 24U)
              | (static_cast<std::uint32_t>(header[21]) << 16U)
              | (static_cast<std::uint32_t>(header[22]) << 8U) | header[23];
    return *width != 0 && *height != 0;
}

[[nodiscard]] bool creates_and_releases_a_padded_bgra_frame()
{
    NativePreviewFrame frame{};
    const auto         status = create_test_frame(3U, 2U, 7U, &frame);
    if (status != PREVIEW_FRAME_STATUS_SUCCESS || frame.width != 3U || frame.height != 2U
        || frame.pixel_format != PREVIEW_PIXEL_FORMAT_BGRA8
        || frame.alpha_mode != PREVIEW_ALPHA_MODE_PREMULTIPLIED || frame.row_stride != 19U
        || frame.data_size != 38U || frame.data == nullptr || frame.frame_handle == nullptr
        || frame.data == frame.frame_handle
        || validate_preview_frame(&frame) != PREVIEW_FRAME_STATUS_SUCCESS) {
        return false;
    }

    release_preview_frame(frame.frame_handle);
    release_preview_frame(nullptr);
    return true;
}

[[nodiscard]] bool rejects_invalid_contracts()
{
    NativePreviewFrame frame{};
    if (create_test_frame(0U, 1U, 0U, &frame) != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
        || create_test_frame(1U, 1U, 0U, nullptr) != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
        || validate_preview_frame(nullptr) != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT) {
        return false;
    }

    frame.width        = 1U;
    frame.height       = 1U;
    frame.pixel_format = PREVIEW_PIXEL_FORMAT_BGRA8;
    frame.alpha_mode   = PREVIEW_ALPHA_MODE_PREMULTIPLIED;
    frame.row_stride   = 3U;
    frame.data         = reinterpret_cast<const std::uint8_t *>(static_cast<std::uintptr_t>(1U));
    frame.data_size    = 3U;
    frame.frame_handle = reinterpret_cast<void *>(static_cast<std::uintptr_t>(2U));
    NativePreviewFrame overflow_output{};
    if (validate_preview_frame(&frame) != PREVIEW_FRAME_STATUS_INVALID_CONTRACT
        || create_test_frame(std::numeric_limits<std::uint32_t>::max(),
                             std::numeric_limits<std::uint32_t>::max(),
                             0U,
                             &overflow_output)
               != PREVIEW_FRAME_STATUS_OVERFLOW) {
        return false;
    }

    frame.row_stride = std::numeric_limits<std::uint64_t>::max();
    frame.data_size  = std::numeric_limits<std::uint64_t>::max();
    frame.height     = 2U;
    return validate_preview_frame(&frame) == PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
}

[[nodiscard]] bool renders_borrowed_pixels_into_a_premultiplied_preview_frame()
{
    constexpr std::array<std::uint8_t, 12> source_pixels{
        200U,
        100U,
        50U,
        128U,
        10U,
        20U,
        30U,
        255U,
        0xcdU,
        0xcdU,
        0xcdU,
        0xcdU,
    };
    const auto request = make_request(2U,
                                      1U,
                                      PREVIEW_INPUT_PIXEL_FORMAT_RGBA8,
                                      12U,
                                      source_pixels.data(),
                                      source_pixels.size(),
                                      k_identity_composition);

    NativePreviewFrame frame{};
    if (create_preview_frame(&request, &frame) != PREVIEW_FRAME_STATUS_SUCCESS || frame.width != 2U
        || frame.height != 1U || frame.pixel_format != PREVIEW_PIXEL_FORMAT_BGRA8
        || frame.alpha_mode != PREVIEW_ALPHA_MODE_PREMULTIPLIED || frame.row_stride != 8U
        || frame.data_size != 8U || frame.data == nullptr || frame.frame_handle == nullptr
        || frame.data[0] != 25U || frame.data[1] != 50U || frame.data[2] != 100U
        || frame.data[3] != 128U || frame.data[4] != 30U || frame.data[5] != 20U
        || frame.data[6] != 10U || frame.data[7] != 255U) {
        release_preview_frame(frame.frame_handle);
        return false;
    }

    release_preview_frame(frame.frame_handle);
    return true;
}

[[nodiscard]] bool renders_the_complete_canvas_through_the_existing_core()
{
    constexpr std::array<std::uint8_t, 3> source_pixels{10U, 20U, 30U};
    const auto                            request = make_request(1U,
                                      1U,
                                      PREVIEW_INPUT_PIXEL_FORMAT_RGB8,
                                      3U,
                                      source_pixels.data(),
                                      source_pixels.size(),
                                      k_border_composition);

    NativePreviewFrame frame{};
    if (create_preview_frame(&request, &frame) != PREVIEW_FRAME_STATUS_SUCCESS || frame.width != 3U
        || frame.height != 3U || frame.row_stride != 12U || frame.data_size != 36U
        || frame.data == nullptr || frame.data[0] != 0U || frame.data[1] != 0U
        || frame.data[2] != 255U || frame.data[3] != 255U || frame.data[16] != 30U
        || frame.data[17] != 20U || frame.data[18] != 10U || frame.data[19] != 255U
        || frame.data[20] != 0U || frame.data[21] != 255U || frame.data[22] != 0U
        || frame.data[23] != 255U) {
        release_preview_frame(frame.frame_handle);
        return false;
    }

    release_preview_frame(frame.frame_handle);
    return true;
}

[[nodiscard]] bool accepts_borrowed_icc_profile_bytes()
{
    const auto project_root =
        std::filesystem::path(__FILE__).parent_path().parent_path().parent_path().parent_path();
    std::ifstream profile_stream(project_root / "third_party/lcms2-2.19.1/testbed/test4.icc",
                                 std::ios::binary | std::ios::ate);
    if (!profile_stream) {
        std::cerr << "could not open borrowed ICC fixture at "
                  << (project_root / "third_party/lcms2-2.19.1/testbed/test4.icc") << '\n';
        return false;
    }

    const auto profile_size = static_cast<std::streamoff>(profile_stream.tellg());
    if (profile_size <= 0 || profile_size > std::numeric_limits<std::streamsize>::max()
        || static_cast<std::uintmax_t>(profile_size) > std::numeric_limits<std::size_t>::max()) {
        std::cerr << "borrowed ICC fixture has invalid size " << profile_size << '\n';
        return false;
    }

    std::vector<std::uint8_t> profile_bytes(static_cast<std::size_t>(profile_size));
    profile_stream.seekg(0);
    profile_stream.read(reinterpret_cast<char *>(profile_bytes.data()),
                        static_cast<std::streamsize>(profile_bytes.size()));
    if (!profile_stream) {
        std::cerr << "could not read borrowed ICC fixture\n";
        return false;
    }

    constexpr std::array<std::uint8_t, 6> source_pixels{
        10U,
        20U,
        30U,
        40U,
        50U,
        60U,
    };
    auto request             = make_request(2U,
                                1U,
                                PREVIEW_INPUT_PIXEL_FORMAT_RGB8,
                                6U,
                                source_pixels.data(),
                                source_pixels.size(),
                                k_identity_composition);
    request.icc_profile_data = profile_bytes.data();
    request.icc_profile_size = profile_bytes.size();

    NativePreviewFrame frame{};
    const auto         status    = create_preview_frame(&request, &frame);
    const auto         succeeded = status == PREVIEW_FRAME_STATUS_SUCCESS && frame.data != nullptr
                           && frame.frame_handle != nullptr
                           && validate_preview_frame(&frame) == PREVIEW_FRAME_STATUS_SUCCESS;
    if (!succeeded) {
        std::cerr << "borrowed ICC preview failed with status " << status
                  << ", frame=" << frame.frame_handle << '\n';
    }
    release_preview_frame(frame.frame_handle);
    return succeeded;
}

[[nodiscard]] bool decodes_and_renders_a_source_file_without_a_prepared_pixel_handle()
{
    const auto project_root =
        std::filesystem::path(__FILE__).parent_path().parent_path().parent_path().parent_path();
    const auto source_path =
        project_root / "tests/Parergon.TemplateContractTests/Fixtures/raster-logos/nikon.png";
    std::uint32_t width  = 0;
    std::uint32_t height = 0;
    if (!try_read_png_size(source_path, &width, &height)) {
        return false;
    }

    const auto                           source_path_utf8 = source_path.u8string();
    const auto                           composition = make_identity_composition(width, height);
    const NativePreviewFileRenderRequest request{
        .source_image_format   = PREVIEW_SOURCE_IMAGE_FORMAT_PNG,
        .source_path_utf8      = reinterpret_cast<const std::uint8_t *>(source_path_utf8.data()),
        .source_path_size      = source_path_utf8.size(),
        .composition_json_utf8 = reinterpret_cast<const std::uint8_t *>(composition.data()),
        .composition_json_size = composition.size(),
    };

    NativePreviewFrame frame{};
    const auto         status    = create_preview_frame_from_file(&request, &frame);
    const auto         succeeded = status == PREVIEW_FRAME_STATUS_SUCCESS && frame.width == width
                           && frame.height == height && frame.data != nullptr
                           && frame.frame_handle != nullptr
                           && validate_preview_frame(&frame) == PREVIEW_FRAME_STATUS_SUCCESS;
    release_preview_frame(frame.frame_handle);
    return succeeded;
}

[[nodiscard]] bool creates_orients_resamples_and_reuses_a_native_preview_proxy()
{
    const auto project_root =
        std::filesystem::path(__FILE__).parent_path().parent_path().parent_path().parent_path();
    const auto source_path =
        project_root / "tests/Parergon.TemplateContractTests/Fixtures/raster-logos/apple.png";
    const auto source_path_utf8 = source_path.u8string();

    const NativePreviewProxyRequest normal_request{
        .source_image_format = PREVIEW_SOURCE_IMAGE_FORMAT_PNG,
        .orientation         = PREVIEW_IMAGE_ORIENTATION_NORMAL,
        .color_configuration = PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB,
        .target_long_edge    = 1024U,
        .source_path_utf8    = reinterpret_cast<const std::uint8_t *>(source_path_utf8.data()),
        .source_path_size    = source_path_utf8.size(),
    };
    NativePreviewProxy normal_proxy{};
    if (create_preview_proxy(&normal_request, &normal_proxy) != PREVIEW_FRAME_STATUS_SUCCESS
        || normal_proxy.width != 835U || normal_proxy.height != 1024U
        || normal_proxy.source_image_format != PREVIEW_SOURCE_IMAGE_FORMAT_PNG
        || normal_proxy.color_configuration != PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB
        || normal_proxy.proxy_handle == nullptr) {
        release_preview_proxy(normal_proxy.proxy_handle);
        return false;
    }

    const auto composition = make_identity_composition(normal_proxy.width, normal_proxy.height);
    const NativePreviewProxyRenderRequest render_request{
        .proxy_handle          = normal_proxy.proxy_handle,
        .composition_json_utf8 = reinterpret_cast<const std::uint8_t *>(composition.data()),
        .composition_json_size = composition.size(),
    };
    NativePreviewFrame first_frame{};
    NativePreviewFrame second_frame{};
    const auto first_status  = create_preview_frame_from_proxy(&render_request, &first_frame);
    const auto second_status = create_preview_frame_from_proxy(&render_request, &second_frame);
    const auto reused_proxy_rendered =
        first_status == PREVIEW_FRAME_STATUS_SUCCESS
        && second_status == PREVIEW_FRAME_STATUS_SUCCESS && first_frame.width == normal_proxy.width
        && first_frame.height == normal_proxy.height && second_frame.width == normal_proxy.width
        && second_frame.height == normal_proxy.height
        && validate_preview_frame(&first_frame) == PREVIEW_FRAME_STATUS_SUCCESS
        && validate_preview_frame(&second_frame) == PREVIEW_FRAME_STATUS_SUCCESS;
    release_preview_frame(first_frame.frame_handle);
    release_preview_frame(second_frame.frame_handle);
    release_preview_proxy(normal_proxy.proxy_handle);
    if (!reused_proxy_rendered) {
        return false;
    }

    const NativePreviewProxyRequest rotated_request{
        .source_image_format = PREVIEW_SOURCE_IMAGE_FORMAT_PNG,
        .orientation         = PREVIEW_IMAGE_ORIENTATION_ROTATE_90_CLOCKWISE,
        .color_configuration = PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB,
        .target_long_edge    = 1024U,
        .source_path_utf8    = reinterpret_cast<const std::uint8_t *>(source_path_utf8.data()),
        .source_path_size    = source_path_utf8.size(),
    };
    NativePreviewProxy rotated_proxy{};
    const auto         status = create_preview_proxy(&rotated_request, &rotated_proxy);
    const auto oriented = status == PREVIEW_FRAME_STATUS_SUCCESS && rotated_proxy.width == 1024U
                          && rotated_proxy.height == 835U && rotated_proxy.proxy_handle != nullptr;
    release_preview_proxy(rotated_proxy.proxy_handle);
    release_preview_proxy(nullptr);
    return oriented;
}

[[nodiscard]] bool rejects_invalid_preview_proxy_requests()
{
    NativePreviewProxy proxy{};
    if (create_preview_proxy(nullptr, &proxy) != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
        || create_preview_proxy(nullptr, nullptr) != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
        || create_preview_frame_from_proxy(nullptr, nullptr)
               != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT) {
        return false;
    }

    const std::array<std::uint8_t, 1> path{static_cast<std::uint8_t>('x')};
    const NativePreviewProxyRequest   invalid_request{
          .source_image_format = PREVIEW_SOURCE_IMAGE_FORMAT_PNG,
          .orientation         = 0U,
          .color_configuration = PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB,
          .target_long_edge    = 1U,
          .source_path_utf8    = path.data(),
          .source_path_size    = path.size(),
    };
    return create_preview_proxy(&invalid_request, &proxy) == PREVIEW_FRAME_STATUS_INVALID_CONTRACT;
}

[[nodiscard]] bool creates_a_jpeg_proxy_at_the_requested_long_edge()
{
    const auto project_root =
        std::filesystem::path(__FILE__).parent_path().parent_path().parent_path().parent_path();
    const auto source_path =
        project_root / "tests/Parergon.TemplateContractTests/Fixtures/raster-logos/DJI.jpg";
    const auto                      source_path_utf8 = source_path.u8string();
    const NativePreviewProxyRequest request{
        .source_image_format = PREVIEW_SOURCE_IMAGE_FORMAT_JPEG,
        .orientation         = PREVIEW_IMAGE_ORIENTATION_NORMAL,
        .color_configuration = PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB,
        .target_long_edge    = 64U,
        .source_path_utf8    = reinterpret_cast<const std::uint8_t *>(source_path_utf8.data()),
        .source_path_size    = source_path_utf8.size(),
    };

    NativePreviewProxy proxy{};
    const auto         status    = create_preview_proxy(&request, &proxy);
    const auto         succeeded = status == PREVIEW_FRAME_STATUS_SUCCESS
                           && std::max(proxy.width, proxy.height) == 64U
                           && proxy.proxy_handle != nullptr;
    release_preview_proxy(proxy.proxy_handle);
    return succeeded;
}

[[nodiscard]] bool rejects_invalid_preview_render_requests()
{
    constexpr std::array<std::uint8_t, 3> source_pixels{0U, 0U, 0U};
    auto                                  request = make_request(1U,
                                1U,
                                PREVIEW_INPUT_PIXEL_FORMAT_RGB8,
                                2U,
                                source_pixels.data(),
                                source_pixels.size(),
                                k_identity_composition);
    NativePreviewFrame                    frame{};
    if (create_preview_frame(nullptr, &frame) != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
        || create_preview_frame(&request, nullptr) != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
        || create_preview_frame(&request, &frame) != PREVIEW_FRAME_STATUS_INVALID_CONTRACT) {
        return false;
    }

    request.row_stride            = 3U;
    request.composition_json_utf8 = reinterpret_cast<const std::uint8_t *>("{");
    request.composition_json_size = 1U;
    return create_preview_frame(&request, &frame) == PREVIEW_FRAME_STATUS_INVALID_CONTRACT
           && frame.frame_handle == nullptr;
}

[[nodiscard]] bool reports_the_native_abi_layout()
{
    NativePreviewFrameAbiLayout layout{};
    return get_native_preview_frame_abi_layout(&layout) == PREVIEW_FRAME_STATUS_SUCCESS
           && layout.struct_size == sizeof(NativePreviewFrame)
           && layout.width_offset == offsetof(NativePreviewFrame, width)
           && layout.height_offset == offsetof(NativePreviewFrame, height)
           && layout.pixel_format_offset == offsetof(NativePreviewFrame, pixel_format)
           && layout.alpha_mode_offset == offsetof(NativePreviewFrame, alpha_mode)
           && layout.row_stride_offset == offsetof(NativePreviewFrame, row_stride)
           && layout.data_offset == offsetof(NativePreviewFrame, data)
           && layout.data_size_offset == offsetof(NativePreviewFrame, data_size)
           && layout.frame_handle_offset == offsetof(NativePreviewFrame, frame_handle);
}

[[nodiscard]] bool reports_the_native_preview_render_request_abi_layout()
{
    NativePreviewRenderRequestAbiLayout layout{};
    return get_native_preview_render_request_abi_layout(&layout) == PREVIEW_FRAME_STATUS_SUCCESS
           && layout.struct_size == sizeof(NativePreviewRenderRequest)
           && layout.width_offset == offsetof(NativePreviewRenderRequest, width)
           && layout.height_offset == offsetof(NativePreviewRenderRequest, height)
           && layout.pixel_format_offset == offsetof(NativePreviewRenderRequest, pixel_format)
           && layout.source_image_format_offset
                  == offsetof(NativePreviewRenderRequest, source_image_format)
           && layout.row_stride_offset == offsetof(NativePreviewRenderRequest, row_stride)
           && layout.data_offset == offsetof(NativePreviewRenderRequest, data)
           && layout.data_size_offset == offsetof(NativePreviewRenderRequest, data_size)
           && layout.icc_profile_data_offset
                  == offsetof(NativePreviewRenderRequest, icc_profile_data)
           && layout.icc_profile_size_offset
                  == offsetof(NativePreviewRenderRequest, icc_profile_size)
           && layout.composition_json_utf8_offset
                  == offsetof(NativePreviewRenderRequest, composition_json_utf8)
           && layout.composition_json_size_offset
                  == offsetof(NativePreviewRenderRequest, composition_json_size);
}

[[nodiscard]] bool reports_the_native_preview_file_render_request_abi_layout()
{
    NativePreviewFileRenderRequestAbiLayout layout{};
    return get_native_preview_file_render_request_abi_layout(&layout)
               == PREVIEW_FRAME_STATUS_SUCCESS
           && layout.struct_size == sizeof(NativePreviewFileRenderRequest)
           && layout.source_image_format_offset
                  == offsetof(NativePreviewFileRenderRequest, source_image_format)
           && layout.source_path_utf8_offset
                  == offsetof(NativePreviewFileRenderRequest, source_path_utf8)
           && layout.source_path_size_offset
                  == offsetof(NativePreviewFileRenderRequest, source_path_size)
           && layout.composition_json_utf8_offset
                  == offsetof(NativePreviewFileRenderRequest, composition_json_utf8)
           && layout.composition_json_size_offset
                  == offsetof(NativePreviewFileRenderRequest, composition_json_size);
}

[[nodiscard]] bool reports_the_native_preview_proxy_abi_layouts()
{
    NativePreviewProxyRequestAbiLayout       request_layout{};
    NativePreviewProxyAbiLayout              proxy_layout{};
    NativePreviewProxyRenderRequestAbiLayout render_layout{};
    return get_native_preview_proxy_request_abi_layout(&request_layout)
               == PREVIEW_FRAME_STATUS_SUCCESS
           && request_layout.struct_size == sizeof(NativePreviewProxyRequest)
           && request_layout.source_image_format_offset
                  == offsetof(NativePreviewProxyRequest, source_image_format)
           && request_layout.orientation_offset == offsetof(NativePreviewProxyRequest, orientation)
           && request_layout.color_configuration_offset
                  == offsetof(NativePreviewProxyRequest, color_configuration)
           && request_layout.target_long_edge_offset
                  == offsetof(NativePreviewProxyRequest, target_long_edge)
           && request_layout.source_path_utf8_offset
                  == offsetof(NativePreviewProxyRequest, source_path_utf8)
           && request_layout.source_path_size_offset
                  == offsetof(NativePreviewProxyRequest, source_path_size)
           && get_native_preview_proxy_abi_layout(&proxy_layout) == PREVIEW_FRAME_STATUS_SUCCESS
           && proxy_layout.struct_size == sizeof(NativePreviewProxy)
           && proxy_layout.width_offset == offsetof(NativePreviewProxy, width)
           && proxy_layout.height_offset == offsetof(NativePreviewProxy, height)
           && proxy_layout.source_image_format_offset
                  == offsetof(NativePreviewProxy, source_image_format)
           && proxy_layout.color_configuration_offset
                  == offsetof(NativePreviewProxy, color_configuration)
           && proxy_layout.proxy_handle_offset == offsetof(NativePreviewProxy, proxy_handle)
           && get_native_preview_proxy_render_request_abi_layout(&render_layout)
                  == PREVIEW_FRAME_STATUS_SUCCESS
           && render_layout.struct_size == sizeof(NativePreviewProxyRenderRequest)
           && render_layout.proxy_handle_offset
                  == offsetof(NativePreviewProxyRenderRequest, proxy_handle)
           && render_layout.composition_json_utf8_offset
                  == offsetof(NativePreviewProxyRenderRequest, composition_json_utf8)
           && render_layout.composition_json_size_offset
                  == offsetof(NativePreviewProxyRenderRequest, composition_json_size);
}

[[nodiscard]] bool validates_diagnostic_buffers_before_writing()
{
    static_assert(sizeof(NativePreviewLayerStatistics) == 32);
    static_assert(sizeof(NativePreviewDiagnostics) == 280);
    static_assert(offsetof(NativePreviewDiagnostics, total_microseconds) == 40);
    static_assert(offsetof(NativePreviewDiagnostics, frame_publish_microseconds) == 272);
    alignas(NativePreviewDiagnostics) std::array<std::uint8_t, sizeof(NativePreviewDiagnostics)>
        sentinel;
    sentinel.fill(0xA5);
    NativePreviewFrame frame{};
    const auto         status = create_diagnostic_preview_frame_from_proxy(
        nullptr, 0, &frame, reinterpret_cast<NativePreviewDiagnostics *>(sentinel.data()), 8U);
    if (status != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT || frame.frame_handle != nullptr)
        return false;
    for (const auto byte : sentinel) {
        if (byte != 0xA5)
            return false;
    }
    NativePreviewDiagnostics statistics{};
    if (create_diagnostic_preview_frame_from_proxy(nullptr, 0, &frame, nullptr, 280)
            != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
        || create_diagnostic_preview_frame_from_proxy(
               nullptr, 2, &frame, &statistics, sizeof(statistics))
               != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT)
        return false;
    return create_diagnostic_preview_frame_from_proxy(
               nullptr, 0, &frame, &statistics, sizeof(statistics))
               == PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
           && statistics.version == 1 && statistics.struct_size == sizeof(statistics)
           && frame.frame_handle == nullptr;
}

[[nodiscard]] bool validates_v2_diagnostic_buffers_before_writing()
{
    static_assert(sizeof(NativePreviewDiagnostics) == 280);
    static_assert(sizeof(NativePreviewPhotoCompositeStatistics) == 88);
    static_assert(sizeof(NativePreviewDiagnosticsV2) == 368);
    static_assert(offsetof(NativePreviewDiagnosticsV2, preview) == 0);
    static_assert(offsetof(NativePreviewDiagnosticsV2, photo_composite) == 280);
    static_assert(offsetof(NativePreviewDiagnosticsV2, photo_composite)
                      + offsetof(NativePreviewPhotoCompositeStatistics, mixed_rows)
                  == 360);
    alignas(NativePreviewDiagnosticsV2) std::array<std::uint8_t, sizeof(NativePreviewDiagnosticsV2)>
        sentinel;
    for (const auto size : {0U, 8U, 280U, 367U}) {
        sentinel.fill(0xA5);
        NativePreviewFrame frame{.width = 77};
        const auto         status = create_diagnostic_preview_frame_v2_from_proxy(
            nullptr,
            0,
            &frame,
            reinterpret_cast<NativePreviewDiagnosticsV2 *>(sentinel.data()),
            size);
        if (status != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT || frame.width != 0
            || frame.frame_handle != nullptr || frame.data != nullptr)
            return false;
        for (const auto byte : sentinel) {
            if (byte != 0xA5)
                return false;
        }
    }
    NativePreviewFrame         frame{};
    NativePreviewDiagnosticsV2 statistics{};
    if (create_diagnostic_preview_frame_v2_from_proxy(
            nullptr, 0, &frame, nullptr, sizeof(statistics))
        != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT)
        return false;
    if (create_diagnostic_preview_frame_v2_from_proxy(
            nullptr, 0, &frame, &statistics, sizeof(statistics))
            != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
        || statistics.preview.struct_size != sizeof(statistics) || statistics.preview.version != 2)
        return false;
    sentinel.fill(0xA5);
    if (create_diagnostic_preview_frame_v2_from_proxy(
            nullptr,
            2,
            &frame,
            reinterpret_cast<NativePreviewDiagnosticsV2 *>(sentinel.data()),
            static_cast<std::uint32_t>(sentinel.size()))
        != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT)
        return false;
    for (const auto byte : sentinel) {
        if (byte != 0xA5)
            return false;
    }
    // A valid statistics buffer is initialized even when the request fails;
    // bytes beyond the V2 contract must remain untouched on every path.
    struct ExtendedStatistics {
        NativePreviewDiagnosticsV2 statistics;
        std::uint64_t              sentinel = 0x123456789ABCDEF0ULL;
    } extended{};
    std::memset(&extended.statistics, 0xA5, sizeof(extended.statistics));
    const auto status = create_diagnostic_preview_frame_v2_from_proxy(
        nullptr, 0, &frame, &extended.statistics, sizeof(extended));
    const NativePreviewPhotoCompositeStatistics empty{};
    return status == PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
           && extended.statistics.preview.struct_size == sizeof(NativePreviewDiagnosticsV2)
           && extended.statistics.preview.version == 2
           && std::memcmp(&extended.statistics.photo_composite, &empty, sizeof(empty)) == 0
           && extended.sentinel == 0x123456789ABCDEF0ULL && frame.frame_handle == nullptr;
}

[[nodiscard]] bool diagnostic_rendering_preserves_pixels_and_reports_stages(bool use_v2 = false)
{
    const auto project_root =
        std::filesystem::path(__FILE__).parent_path().parent_path().parent_path().parent_path();
    const auto path =
        (project_root / "tests/Parergon.TemplateContractTests/Fixtures/raster-logos/apple.png")
            .u8string();
    const NativePreviewProxyRequest request{
        .source_image_format = PREVIEW_SOURCE_IMAGE_FORMAT_PNG,
        .orientation         = PREVIEW_IMAGE_ORIENTATION_NORMAL,
        .color_configuration = PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB,
        .target_long_edge    = 640,
        .source_path_utf8    = reinterpret_cast<const std::uint8_t *>(path.data()),
        .source_path_size    = path.size(),
    };
    NativePreviewProxy proxy{};
    if (create_preview_proxy(&request, &proxy) != PREVIEW_FRAME_STATUS_SUCCESS)
        return false;
    auto composition = make_identity_composition(proxy.width, proxy.height);
    composition.insert(
        1,
        "\"background\":{\"mode\":\"image\",\"blurIntensity\":0.5},"
        "\"photo\":{\"cornerRadiusPx\":6.0,\"shadow\":{\"blurRadiusPx\":10.0,\"opacity\":0.3}},");
    const NativePreviewProxyRenderRequest render_request{
        .proxy_handle          = proxy.proxy_handle,
        .composition_json_utf8 = reinterpret_cast<const std::uint8_t *>(composition.data()),
        .composition_json_size = composition.size(),
    };
    NativePreviewFrame reference{};
    if (create_preview_frame_from_proxy(&render_request, &reference)
        != PREVIEW_FRAME_STATUS_SUCCESS) {
        release_preview_proxy(proxy.proxy_handle);
        return false;
    }
    bool succeeded      = true;
    bool layered_warmed = false;
    for (const auto mode : {0U, 1U, 1U}) {
        struct ExtendedStatistics {
            NativePreviewDiagnostics statistics;
            std::uint64_t            sentinel = 0x123456789ABCDEF0ULL;
        } extended{};
        struct ExtendedStatisticsV2 {
            NativePreviewDiagnosticsV2 statistics;
            std::uint64_t              sentinel = 0x123456789ABCDEF0ULL;
        } extended_v2{};
        // Poison each call, including the warm cache call. Zero photo timings
        // must be produced by Native, not inherited from caller initialization.
        std::memset(&extended_v2.statistics, 0xA5, sizeof(extended_v2.statistics));
        NativePreviewFrame candidate{};
        const auto v2_size = static_cast<std::uint32_t>(mode == 0U ? sizeof(extended_v2.statistics)
                                                                   : sizeof(extended_v2));
        const auto status =
            use_v2 ? create_diagnostic_preview_frame_v2_from_proxy(
                         &render_request, mode, &candidate, &extended_v2.statistics, v2_size)
                   : create_diagnostic_preview_frame_from_proxy(
                         &render_request, mode, &candidate, &extended.statistics, sizeof(extended));
        const auto &statistics = use_v2 ? extended_v2.statistics.preview : extended.statistics;
        succeeded              = succeeded && status == PREVIEW_FRAME_STATUS_SUCCESS
                    && candidate.data_size == reference.data_size
                    && candidate.width == reference.width && candidate.height == reference.height
                    && candidate.row_stride == reference.row_stride && candidate.data != nullptr
                    && std::memcmp(candidate.data,
                                   reference.data,
                                   static_cast<std::size_t>(reference.data_size))
                           == 0
                    && extended.sentinel == 0x123456789ABCDEF0ULL
                    && extended_v2.sentinel == 0x123456789ABCDEF0ULL
                    && statistics.struct_size
                           == (use_v2 ? sizeof(NativePreviewDiagnosticsV2)
                                      : sizeof(NativePreviewDiagnostics))
                    && statistics.version == (use_v2 ? 2U : 1U)
                    && statistics.total_microseconds >= statistics.raster_render_microseconds
                    && statistics.raster_render_microseconds > 0
                    && statistics.composition_parse_microseconds > 0
                    && statistics.output_pack_microseconds > 0
                    && statistics.layers.base_reused == (mode == 1U && layered_warmed ? 1U : 0U);
        if (use_v2) {
            const auto &photo = extended_v2.statistics.photo_composite;
            // Photo durations accumulate worker time, while source_place is
            // elapsed wall time. Overlapping workers need no parent bound.
            succeeded = succeeded && photo.opaque_rows <= proxy.height
                        && photo.transparent_rows <= proxy.height
                        && photo.mixed_rows <= proxy.height;
        }
        if (statistics.layers.base_reused == 0) {
            succeeded =
                succeeded && statistics.background_cover_microseconds > 0
                && statistics.background_blur_microseconds > 0
                && statistics.background_downsample_microseconds > 0
                && statistics.background_gaussian_horizontal_microseconds > 0
                && statistics.background_gaussian_vertical_microseconds > 0
                && statistics.background_upsample_microseconds > 0
                && statistics.photo_prepare_microseconds > 0
                && statistics.source_place_microseconds >= statistics.photo_prepare_microseconds
                && statistics.background_blur_microseconds
                       >= statistics.background_downsample_microseconds
                              + statistics.background_gaussian_horizontal_microseconds
                              + statistics.background_gaussian_vertical_microseconds
                              + statistics.background_upsample_microseconds;
        } else {
            succeeded = succeeded && mode == 1 && statistics.background_cover_microseconds == 0
                        && statistics.background_blur_microseconds == 0
                        && statistics.photo_prepare_microseconds == 0
                        && statistics.base_clone_microseconds > 0;
            if (use_v2) {
                const NativePreviewPhotoCompositeStatistics empty{};
                succeeded =
                    succeeded
                    && std::memcmp(&extended_v2.statistics.photo_composite, &empty, sizeof(empty))
                           == 0;
            }
        }
        layered_warmed = layered_warmed || mode == 1U;
        release_preview_frame(candidate.frame_handle);
    }
    release_preview_frame(reference.frame_handle);
    release_preview_proxy(proxy.proxy_handle);
    return succeeded;
}

[[nodiscard]] bool renders_v11_viewport_roi_through_diagnostic_proxy_api()
{
    const auto project_root =
        std::filesystem::path(__FILE__).parent_path().parent_path().parent_path().parent_path();
    const auto path =
        (project_root / "tests/Parergon.TemplateContractTests/Fixtures/raster-logos/apple.png")
            .u8string();
    const NativePreviewProxyRequest request{
        .source_image_format = PREVIEW_SOURCE_IMAGE_FORMAT_PNG,
        .orientation         = PREVIEW_IMAGE_ORIENTATION_NORMAL,
        .color_configuration = PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB,
        .target_long_edge    = 640,
        .source_path_utf8    = reinterpret_cast<const std::uint8_t *>(path.data()),
        .source_path_size    = path.size(),
    };
    NativePreviewProxy proxy{};
    if (create_preview_proxy(&request, &proxy) != PREVIEW_FRAME_STATUS_SUCCESS)
        return false;

    const double vw = static_cast<double>(proxy.width) * 2.0 + 40.0;
    const double vh = static_cast<double>(proxy.height) * 2.0 + 120.0;
    const std::string composition =
        "{\"viewport\":{\"virtualCanvasWidthPx\":" + std::to_string(vw)
        + ",\"virtualCanvasHeightPx\":" + std::to_string(vh)
        + ",\"photoBoundsPx\":{\"x\":20.0,\"y\":20.0,\"width\":"
        + std::to_string(static_cast<double>(proxy.width) * 2.0)
        + ",\"height\":" + std::to_string(static_cast<double>(proxy.height) * 2.0)
        + "},\"originXPx\":0.0,\"originYPx\":"
        + std::to_string(static_cast<double>(proxy.height) * 2.0)
        + ",\"outputSize\":{\"width\":400,\"height\":140}},"
        + "\"photo\":{\"cornerRadiusPx\":0.0,\"shadow\":{\"blurRadiusPx\":16.0,\"opacity\":0.3}},"
        + "\"layout\":{\"canvasSize\":{\"width\":400,\"height\":140},"
        + "\"imageBounds\":{\"x\":0,\"y\":0,\"width\":1,\"height\":1},"
        + "\"frame\":{\"top\":{\"type\":\"none\",\"bounds\":{\"x\":0,\"y\":0,\"width\":0,\"height\":0},\"color\":null,\"placementId\":null},"
        + "\"right\":{\"type\":\"none\",\"bounds\":{\"x\":0,\"y\":0,\"width\":0,\"height\":0},\"color\":null,\"placementId\":null},"
        + "\"bottom\":{\"type\":\"infoBar\",\"bounds\":{\"x\":0,\"y\":20,\"width\":400,\"height\":120},\"color\":null,\"placementId\":\"bar\"},"
        + "\"left\":{\"type\":\"none\",\"bounds\":{\"x\":0,\"y\":0,\"width\":0,\"height\":0},\"color\":null,\"placementId\":null}},"
        + "\"overlays\":[]},"
        + "\"infoBarPlacements\":[{\"id\":\"bar\",\"backgroundColor\":\"#FFFFFFFF\",\"items\":[]}],"
        + "\"background\":{\"mode\":\"solid\",\"blurIntensity\":0.0,\"solidColor\":\"#FFFFFFFF\"}}";
    const NativePreviewProxyRenderRequest render_request{
        .proxy_handle          = proxy.proxy_handle,
        .composition_json_utf8 = reinterpret_cast<const std::uint8_t *>(composition.data()),
        .composition_json_size = composition.size(),
    };
    NativePreviewFrame         frame{};
    NativePreviewDiagnosticsV2 diagnostics{};
    const auto                 status = create_diagnostic_preview_frame_v2_from_proxy(
        &render_request, 1U, &frame, &diagnostics, sizeof(diagnostics));
    const bool ok = status == PREVIEW_FRAME_STATUS_SUCCESS && frame.width == 400
                    && frame.height == 140 && frame.data != nullptr;
    if (frame.frame_handle != nullptr) {
        release_preview_frame(frame.frame_handle);
    }
    release_preview_proxy(proxy.proxy_handle);
    return ok;
}

[[nodiscard]] bool creates_raw_preview_frame_from_proxy_with_downscale_abi_and_zero_cache_pollution()
{
    NativePreviewProxyRawFrameRequestAbiLayout layout{};
    if (get_native_preview_proxy_raw_frame_request_abi_layout(nullptr)
            != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
        || get_native_preview_proxy_raw_frame_request_abi_layout(&layout)
               != PREVIEW_FRAME_STATUS_SUCCESS
        || layout.struct_size != sizeof(NativePreviewProxyRawFrameRequest)
        || layout.proxy_handle_offset != offsetof(NativePreviewProxyRawFrameRequest, proxy_handle)
        || layout.target_long_edge_offset
               != offsetof(NativePreviewProxyRawFrameRequest, target_long_edge)) {
        return false;
    }

    NativePreviewFrame frame{};
    if (create_raw_preview_frame_from_proxy(nullptr, &frame)
            != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT
        || create_raw_preview_frame_from_proxy(nullptr, nullptr)
               != PREVIEW_FRAME_STATUS_INVALID_ARGUMENT) {
        return false;
    }

    const NativePreviewProxyRawFrameRequest null_handle_request{
        .proxy_handle     = nullptr,
        .target_long_edge = 0U,
    };
    if (create_raw_preview_frame_from_proxy(&null_handle_request, &frame)
        != PREVIEW_FRAME_STATUS_INVALID_CONTRACT) {
        return false;
    }

    const auto image_path =
        std::filesystem::path(__FILE__).parent_path().parent_path().parent_path().parent_path()
        / "tests/TestsPhotos/DSC_0411-3.jpg";
    const auto                    path_utf8 = image_path.u8string();
    const NativePreviewProxyRequest proxy_request{
        .source_image_format = PREVIEW_SOURCE_IMAGE_FORMAT_JPEG,
        .orientation         = PREVIEW_IMAGE_ORIENTATION_NORMAL,
        .color_configuration = PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB,
        .target_long_edge    = 512U,
        .source_path_utf8    = reinterpret_cast<const std::uint8_t *>(path_utf8.data()),
        .source_path_size    = path_utf8.size(),
    };
    NativePreviewProxy proxy{};
    if (create_preview_proxy(&proxy_request, &proxy) != PREVIEW_FRAME_STATUS_SUCCESS
        || proxy.proxy_handle == nullptr) {
        return false;
    }

    // 1. Full proxy size raw frame (target_long_edge == 0)
    const NativePreviewProxyRawFrameRequest full_raw_request{
        .proxy_handle     = proxy.proxy_handle,
        .target_long_edge = 0U,
    };
    NativePreviewFrame full_raw_frame{};
    bool               ok =
        create_raw_preview_frame_from_proxy(&full_raw_request, &full_raw_frame)
            == PREVIEW_FRAME_STATUS_SUCCESS
        && full_raw_frame.width == proxy.width && full_raw_frame.height == proxy.height
        && validate_preview_frame(&full_raw_frame) == PREVIEW_FRAME_STATUS_SUCCESS;
    release_preview_frame(full_raw_frame.frame_handle);

    // 2. Downscaled raw frame (target_long_edge < proxy long edge)
    const NativePreviewProxyRawFrameRequest small_raw_request{
        .proxy_handle     = proxy.proxy_handle,
        .target_long_edge = 128U,
    };
    NativePreviewFrame small_raw_frame{};
    ok = ok
         && create_raw_preview_frame_from_proxy(&small_raw_request, &small_raw_frame)
                == PREVIEW_FRAME_STATUS_SUCCESS
         && std::max(small_raw_frame.width, small_raw_frame.height) == 128U
         && validate_preview_frame(&small_raw_frame) == PREVIEW_FRAME_STATUS_SUCCESS;
    release_preview_frame(small_raw_frame.frame_handle);

    // 3. Verify LayeredFrameRenderer base cache was not polluted by raw frames
    const std::string composition =
        "{\"layout\":{\"canvasSize\":{\"width\":" + std::to_string(proxy.width)
        + ",\"height\":" + std::to_string(proxy.height)
        + "},\"imageBounds\":{\"x\":0,\"y\":0,\"width\":" + std::to_string(proxy.width)
        + ",\"height\":" + std::to_string(proxy.height)
        + "},\"frame\":{\"top\":{\"type\":\"none\",\"bounds\":{\"x\":0,\"y\":0,\"width\":0,\"height\":0},\"color\":null,\"placementId\":null},"
        + "\"right\":{\"type\":\"none\",\"bounds\":{\"x\":0,\"y\":0,\"width\":0,\"height\":0},\"color\":null,\"placementId\":null},"
        + "\"bottom\":{\"type\":\"none\",\"bounds\":{\"x\":0,\"y\":0,\"width\":0,\"height\":0},\"color\":null,\"placementId\":null},"
        + "\"left\":{\"type\":\"none\",\"bounds\":{\"x\":0,\"y\":0,\"width\":0,\"height\":0},\"color\":null,\"placementId\":null}},"
        + "\"overlays\":[]},\"infoBarPlacements\":[],"
        + "\"background\":{\"mode\":\"solid\",\"blurIntensity\":0.0}}";
    const NativePreviewProxyRenderRequest layered_request{
        .proxy_handle          = proxy.proxy_handle,
        .composition_json_utf8 = reinterpret_cast<const std::uint8_t *>(composition.data()),
        .composition_json_size = composition.size(),
    };
    NativePreviewFrame           layered_frame{};
    NativePreviewLayerStatistics layer_stats{};
    ok = ok
         && create_layered_preview_frame_from_proxy(&layered_request, &layered_frame, &layer_stats)
                == PREVIEW_FRAME_STATUS_SUCCESS
         && layer_stats.base_reused == 0U && layer_stats.cached_bases == 1U;
    release_preview_frame(layered_frame.frame_handle);
    release_preview_proxy(proxy.proxy_handle);
    return ok;
}

} // namespace

int main()
{
    if (get_native_render_contract_version() != 13) {
        return 19;
    }
    if (!creates_raw_preview_frame_from_proxy_with_downscale_abi_and_zero_cache_pollution()) {
        return 21;
    }
    if (!renders_v11_viewport_roi_through_diagnostic_proxy_api()) {
        return 20;
    }
    if (!creates_and_releases_a_padded_bgra_frame()) {
        return 1;
    }
    if (!rejects_invalid_contracts()) {
        return 2;
    }
    if (!renders_borrowed_pixels_into_a_premultiplied_preview_frame()) {
        return 3;
    }
    if (!renders_the_complete_canvas_through_the_existing_core()) {
        return 4;
    }
    if (!accepts_borrowed_icc_profile_bytes()) {
        return 5;
    }
    if (!decodes_and_renders_a_source_file_without_a_prepared_pixel_handle()) {
        return 6;
    }
    if (!creates_orients_resamples_and_reuses_a_native_preview_proxy()) {
        return 7;
    }
    if (!creates_a_jpeg_proxy_at_the_requested_long_edge()) {
        return 8;
    }
    if (!rejects_invalid_preview_proxy_requests()) {
        return 9;
    }
    if (!rejects_invalid_preview_render_requests()) {
        return 10;
    }
    if (!reports_the_native_abi_layout()) {
        return 11;
    }
    if (!reports_the_native_preview_render_request_abi_layout()) {
        return 12;
    }
    if (!reports_the_native_preview_file_render_request_abi_layout()) {
        return 13;
    }
    if (!reports_the_native_preview_proxy_abi_layouts()) {
        return 14;
    }
    if (!validates_diagnostic_buffers_before_writing()) {
        return 15;
    }
    if (!diagnostic_rendering_preserves_pixels_and_reports_stages()) {
        return 16;
    }
    if (!validates_v2_diagnostic_buffers_before_writing()) {
        return 17;
    }
    if (!diagnostic_rendering_preserves_pixels_and_reports_stages(true)) {
        return 18;
    }
    return 0;
}
