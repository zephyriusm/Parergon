#pragma once

#include <stdint.h>

#if defined(_WIN32) && defined(WATERMARK_RENDERER_BUILD)
#define WATERMARK_RENDERER_EXPORT __declspec(dllexport)
#elif defined(_WIN32)
#define WATERMARK_RENDERER_EXPORT __declspec(dllimport)
#else
#define WATERMARK_RENDERER_EXPORT __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
#define WATERMARK_RENDERER_NOEXCEPT noexcept
extern "C" {
#else
#define WATERMARK_RENDERER_NOEXCEPT
#endif

enum PreviewPixelFormat {
    PREVIEW_PIXEL_FORMAT_UNKNOWN = 0,
    PREVIEW_PIXEL_FORMAT_BGRA8   = 1,
};

enum PreviewAlphaMode {
    PREVIEW_ALPHA_MODE_UNKNOWN       = 0,
    PREVIEW_ALPHA_MODE_PREMULTIPLIED = 1,
};

/// <summary>
/// Borrowed prepared-pixel layouts accepted by create_preview_frame. RGBA
/// inputs use straight alpha, matching watermark_core::PixelBuffer.
/// </summary>
enum PreviewInputPixelFormat {
    PREVIEW_INPUT_PIXEL_FORMAT_UNKNOWN = 0,
    PREVIEW_INPUT_PIXEL_FORMAT_RGB8    = 1,
    PREVIEW_INPUT_PIXEL_FORMAT_RGBA8   = 2,
    PREVIEW_INPUT_PIXEL_FORMAT_RGB16   = 3,
    PREVIEW_INPUT_PIXEL_FORMAT_RGBA16  = 4,
};

/// <summary>
/// The source container identity retained by the internal DecodedImage while
/// rendering. No encoded file is read by this API.
/// </summary>
enum PreviewSourceImageFormat {
    PREVIEW_SOURCE_IMAGE_FORMAT_UNKNOWN = 0,
    PREVIEW_SOURCE_IMAGE_FORMAT_JPEG    = 1,
    PREVIEW_SOURCE_IMAGE_FORMAT_PNG     = 2,
};

enum PreviewFrameStatus {
    PREVIEW_FRAME_STATUS_SUCCESS           = 0,
    PREVIEW_FRAME_STATUS_INVALID_ARGUMENT  = 1,
    PREVIEW_FRAME_STATUS_INVALID_CONTRACT  = 2,
    PREVIEW_FRAME_STATUS_OVERFLOW          = 3,
    PREVIEW_FRAME_STATUS_ALLOCATION_FAILED = 4,
    PREVIEW_FRAME_STATUS_INTERNAL_ERROR    = 5,
};

/// <summary>
/// The source colour interpretation retained by a Native preview proxy. The
/// first ABI version preserves a decoded source ICC profile when present and
/// converts the final preview frame to sRGB.
/// </summary>
enum PreviewColorConfiguration {
    PREVIEW_COLOR_CONFIGURATION_UNKNOWN            = 0,
    PREVIEW_COLOR_CONFIGURATION_SOURCE_ICC_TO_SRGB = 1,
};

/// <summary>
/// EXIF orientation values. A proxy normalizes the decoded pixels before any
/// composition is resolved, so its reported dimensions are display-oriented.
/// </summary>
enum PreviewImageOrientation {
    PREVIEW_IMAGE_ORIENTATION_NORMAL                     = 1,
    PREVIEW_IMAGE_ORIENTATION_FLIP_HORIZONTAL            = 2,
    PREVIEW_IMAGE_ORIENTATION_ROTATE_180                 = 3,
    PREVIEW_IMAGE_ORIENTATION_FLIP_VERTICAL              = 4,
    PREVIEW_IMAGE_ORIENTATION_TRANSPOSE                  = 5,
    PREVIEW_IMAGE_ORIENTATION_ROTATE_90_CLOCKWISE        = 6,
    PREVIEW_IMAGE_ORIENTATION_TRANSVERSE                 = 7,
    PREVIEW_IMAGE_ORIENTATION_ROTATE_90_COUNTERCLOCKWISE = 8,
};

typedef void *FrameHandle;
typedef void *PreviewProxyHandle;

/// <summary>
/// A non-owning description of a Native preview frame. FrameHandle owns the
/// complete frame lifetime; Data must never be released independently.
/// </summary>
typedef struct NativePreviewFrame {
    uint32_t       width;
    uint32_t       height;
    uint32_t       pixel_format;
    uint32_t       alpha_mode;
    uint64_t       row_stride;
    const uint8_t *data;
    uint64_t       data_size;
    FrameHandle    frame_handle;
} NativePreviewFrame;

/// <summary>
/// A synchronous, borrowed input for Native preview rendering. Data,
/// icc_profile_data, and composition_json_utf8 are never retained after
/// create_preview_frame returns. composition_json_utf8 must contain the
/// resolved v6 composition object (layout plus infoBarPlacements), not a
/// full export request and not a legacy effectiveTemplate payload.
/// </summary>
typedef struct NativePreviewRenderRequest {
    uint32_t       width;
    uint32_t       height;
    uint32_t       pixel_format;
    uint32_t       source_image_format;
    uint64_t       row_stride;
    const uint8_t *data;
    uint64_t       data_size;
    const uint8_t *icc_profile_data;
    uint64_t       icc_profile_size;
    const uint8_t *composition_json_utf8;
    uint64_t       composition_json_size;
} NativePreviewRenderRequest;

/// <summary>
/// A synchronous file-based preview request. Native decodes and prepares the
/// source itself, so this API never exposes a long-lived prepared-pixel
/// handle. source_path_utf8 and composition_json_utf8 are borrowed only for
/// the duration of create_preview_frame_from_file.
/// </summary>
typedef struct NativePreviewFileRenderRequest {
    uint32_t       source_image_format;
    const uint8_t *source_path_utf8;
    uint64_t       source_path_size;
    const uint8_t *composition_json_utf8;
    uint64_t       composition_json_size;
} NativePreviewFileRenderRequest;

/// <summary>
/// A synchronous borrowed request that creates one Native-owned source proxy.
/// target_long_edge is the display-oriented source long edge; zero requests
/// the original decoded resolution. Native may use libjpeg-turbo scaled decode
/// before its controlled resample, but the output dimensions always preserve
/// the source aspect ratio.
/// </summary>
typedef struct NativePreviewProxyRequest {
    uint32_t       source_image_format;
    uint32_t       orientation;
    uint32_t       color_configuration;
    uint32_t       target_long_edge;
    const uint8_t *source_path_utf8;
    uint64_t       source_path_size;
} NativePreviewProxyRequest;

/// <summary>
/// A non-owning description of a Native-owned prepared source proxy. The
/// handle owns all decoded and resampled pixel/profile resources. No pixel
/// pointer crosses this ABI boundary.
/// </summary>
typedef struct NativePreviewProxy {
    uint32_t           width;
    uint32_t           height;
    uint32_t           source_image_format;
    uint32_t           color_configuration;
    PreviewProxyHandle proxy_handle;
} NativePreviewProxy;

/// <summary>
/// A borrowed render request over an existing NativePreviewProxy. The proxy
/// handle must remain owned by the caller until this synchronous call returns.
/// </summary>
typedef struct NativePreviewProxyRenderRequest {
    PreviewProxyHandle proxy_handle;
    const uint8_t     *composition_json_utf8;
    uint64_t           composition_json_size;
} NativePreviewProxyRenderRequest;

/// <summary>
/// A lightweight raw preview request over an existing NativePreviewProxy.
/// Publishes the oriented source proxy directly to sRGB BGRA8 without invoking
/// RasterFrameRenderer or LayeredFrameRenderer. When target_long_edge is
/// positive and smaller than the proxy long edge, the proxy is downsampled
/// before color conversion.
/// </summary>
typedef struct NativePreviewProxyRawFrameRequest {
    PreviewProxyHandle proxy_handle;
    uint32_t           target_long_edge;
} NativePreviewProxyRawFrameRequest;

/// <summary>
/// Native layout data for ABI conformance tests.
/// </summary>
typedef struct NativePreviewFrameAbiLayout {
    uint32_t struct_size;
    uint32_t width_offset;
    uint32_t height_offset;
    uint32_t pixel_format_offset;
    uint32_t alpha_mode_offset;
    uint32_t row_stride_offset;
    uint32_t data_offset;
    uint32_t data_size_offset;
    uint32_t frame_handle_offset;
} NativePreviewFrameAbiLayout;

/// <summary>
/// Native layout data for NativePreviewRenderRequest P/Invoke conformance
/// tests.
/// </summary>
typedef struct NativePreviewRenderRequestAbiLayout {
    uint32_t struct_size;
    uint32_t width_offset;
    uint32_t height_offset;
    uint32_t pixel_format_offset;
    uint32_t source_image_format_offset;
    uint32_t row_stride_offset;
    uint32_t data_offset;
    uint32_t data_size_offset;
    uint32_t icc_profile_data_offset;
    uint32_t icc_profile_size_offset;
    uint32_t composition_json_utf8_offset;
    uint32_t composition_json_size_offset;
} NativePreviewRenderRequestAbiLayout;

/// <summary>
/// Native layout data for NativePreviewFileRenderRequest P/Invoke conformance
/// tests.
/// </summary>
typedef struct NativePreviewFileRenderRequestAbiLayout {
    uint32_t struct_size;
    uint32_t source_image_format_offset;
    uint32_t source_path_utf8_offset;
    uint32_t source_path_size_offset;
    uint32_t composition_json_utf8_offset;
    uint32_t composition_json_size_offset;
} NativePreviewFileRenderRequestAbiLayout;

typedef struct NativePreviewProxyRequestAbiLayout {
    uint32_t struct_size;
    uint32_t source_image_format_offset;
    uint32_t orientation_offset;
    uint32_t color_configuration_offset;
    uint32_t target_long_edge_offset;
    uint32_t source_path_utf8_offset;
    uint32_t source_path_size_offset;
} NativePreviewProxyRequestAbiLayout;

typedef struct NativePreviewProxyAbiLayout {
    uint32_t struct_size;
    uint32_t width_offset;
    uint32_t height_offset;
    uint32_t source_image_format_offset;
    uint32_t color_configuration_offset;
    uint32_t proxy_handle_offset;
} NativePreviewProxyAbiLayout;

typedef struct NativePreviewProxyRenderRequestAbiLayout {
    uint32_t struct_size;
    uint32_t proxy_handle_offset;
    uint32_t composition_json_utf8_offset;
    uint32_t composition_json_size_offset;
} NativePreviewProxyRenderRequestAbiLayout;

typedef struct NativePreviewProxyRawFrameRequestAbiLayout {
    uint32_t struct_size;
    uint32_t proxy_handle_offset;
    uint32_t target_long_edge_offset;
} NativePreviewProxyRawFrameRequestAbiLayout;

/// <summary>
/// Creates a diagnostic BGRA8-premultiplied frame with a deterministic pixel
/// pattern. This API performs no image, template, or renderer work.
/// </summary>
WATERMARK_RENDERER_EXPORT int32_t create_test_frame(uint32_t            width,
                                                    uint32_t            height,
                                                    uint32_t            row_padding_bytes,
                                                    NativePreviewFrame *output)
    WATERMARK_RENDERER_NOEXCEPT;

/// <summary>
/// Renders borrowed prepared pixels with a resolved v6 composition plan and
/// returns an independently owned sRGB BGRA8-premultiplied preview frame.
/// A successful output must be released with release_preview_frame.
/// </summary>
WATERMARK_RENDERER_EXPORT int32_t create_preview_frame(const NativePreviewRenderRequest *request,
                                                       NativePreviewFrame               *output)
    WATERMARK_RENDERER_NOEXCEPT;

/// <summary>
/// Decodes the supplied JPEG or PNG source, renders the resolved v6
/// composition, and returns an independently owned sRGB
/// BGRA8-premultiplied preview frame.
/// </summary>
WATERMARK_RENDERER_EXPORT int32_t
create_preview_frame_from_file(const NativePreviewFileRenderRequest *request,
                               NativePreviewFrame *output) WATERMARK_RENDERER_NOEXCEPT;

/// <summary>
/// Decodes, orientation-normalizes, and optionally downsamples a JPEG or PNG
/// into a Native-owned proxy. A successful result must be released with
/// release_preview_proxy.
/// </summary>
WATERMARK_RENDERER_EXPORT int32_t create_preview_proxy(const NativePreviewProxyRequest *request,
                                                       NativePreviewProxy              *output)
    WATERMARK_RENDERER_NOEXCEPT;

/// <summary>
/// Renders a resolved v6 composition over a prepared proxy and returns an
/// independently owned sRGB BGRA8-premultiplied preview frame.
/// </summary>
WATERMARK_RENDERER_EXPORT int32_t
create_preview_frame_from_proxy(const NativePreviewProxyRenderRequest *request,
                                NativePreviewFrame *output) WATERMARK_RENDERER_NOEXCEPT;

/// <summary>
/// Publishes the raw oriented image from an existing preview proxy directly to
/// sRGB BGRA8-premultiplied without invoking RasterFrameRenderer or polluting
/// the layered base cache.
/// </summary>
WATERMARK_RENDERER_EXPORT int32_t
create_raw_preview_frame_from_proxy(const NativePreviewProxyRawFrameRequest *request,
                                    NativePreviewFrame *output) WATERMARK_RENDERER_NOEXCEPT;

typedef struct NativePreviewLayerStatistics {
    uint64_t base_render_microseconds;
    uint64_t content_render_microseconds;
    uint64_t cached_pixel_bytes;
    uint32_t cached_bases;
    uint32_t base_reused;
} NativePreviewLayerStatistics;

// Experimental producer. Output ownership and pixels match the normal proxy
// producer. Cached bases live only as long as this proxy (128 MiB / 6 entries).
WATERMARK_RENDERER_EXPORT int32_t create_layered_preview_frame_from_proxy(
    const NativePreviewProxyRenderRequest *request,
    NativePreviewFrame                    *output,
    NativePreviewLayerStatistics          *statistics) WATERMARK_RENDERER_NOEXCEPT;

// Versioned, opt-in diagnostics. The blur/content fields are inclusive parent
// stages; their child fields must not be added to them. All durations are wall
// time in microseconds. No pixel, ICC, composition or source data is retained.
typedef struct NativePreviewDiagnostics {
    uint32_t                     struct_size;
    uint32_t                     version;
    NativePreviewLayerStatistics layers;
    uint64_t                     total_microseconds;
    uint64_t                     composition_parse_microseconds;
    uint64_t                     raster_render_microseconds;
    uint64_t                     canvas_allocate_microseconds;
    uint64_t                     canvas_clear_microseconds;
    uint64_t                     background_cover_microseconds;
    uint64_t                     background_blur_microseconds;
    uint64_t                     background_downsample_microseconds;
    uint64_t                     background_gaussian_horizontal_microseconds;
    uint64_t                     background_gaussian_vertical_microseconds;
    uint64_t                     background_upsample_microseconds;
    uint64_t                     photo_prepare_microseconds;
    uint64_t                     source_place_microseconds;
    uint64_t                     border_render_microseconds;
    uint64_t                     shadow_microseconds;
    uint64_t                     content_render_microseconds;
    uint64_t                     text_measure_microseconds;
    uint64_t                     text_rasterize_microseconds;
    uint64_t                     text_composite_microseconds;
    uint64_t                     logo_decode_microseconds;
    uint64_t                     logo_resize_microseconds;
    uint64_t                     logo_composite_microseconds;
    uint64_t                     connector_render_microseconds;
    uint64_t                     base_clone_microseconds;
    uint64_t                     color_transform_microseconds;
    uint64_t                     raster_other_microseconds;
    uint64_t                     output_icc_microseconds;
    uint64_t                     output_allocate_microseconds;
    uint64_t                     output_pack_microseconds;
    uint64_t                     frame_publish_microseconds;
} NativePreviewDiagnostics;

// statistics_size is checked before any statistics memory is written. Version
// 1 requires at least sizeof(NativePreviewDiagnostics); excess bytes are untouched.
// use_layers accepts only 0 (normal) or 1 (experimental bounded base cache).
WATERMARK_RENDERER_EXPORT int32_t
create_diagnostic_preview_frame_from_proxy(const NativePreviewProxyRenderRequest *request,
                                           uint32_t                               use_layers,
                                           NativePreviewFrame                    *output,
                                           NativePreviewDiagnostics              *statistics,
                                           uint32_t statistics_size) WATERMARK_RENDERER_NOEXCEPT;

// Photo-composite stage durations accumulate each worker's elapsed intervals;
// overlapping workers can exceed the source_place wall time. Counts refer to
// actual clipped rows. The enclosing preview stages retain wall-clock timing.
typedef struct NativePreviewPhotoCompositeStatistics {
    uint64_t profile_resolve_microseconds;
    uint64_t transform_create_microseconds;
    uint64_t alpha_scan_microseconds;
    uint64_t source_to_xyz_microseconds;
    uint64_t destination_to_xyz_microseconds;
    uint64_t blend_microseconds;
    uint64_t from_xyz_microseconds;
    uint64_t copy_microseconds;
    uint64_t opaque_rows;
    uint64_t transparent_rows;
    uint64_t mixed_rows;
} NativePreviewPhotoCompositeStatistics;

// Independent V2 entry: V1 remains exactly 280 bytes / version 1. The V2
// preview prefix reports sizeof(NativePreviewDiagnosticsV2) (368 bytes) / version 2.
typedef struct NativePreviewDiagnosticsV2 {
    NativePreviewDiagnostics              preview;
    NativePreviewPhotoCompositeStatistics photo_composite;
} NativePreviewDiagnosticsV2;

/// Highest supported JSON render contract version. New callers must query this
/// before sending version-specific fields through the unversioned preview ABI.
WATERMARK_RENDERER_EXPORT uint32_t get_native_render_contract_version(void)
    WATERMARK_RENDERER_NOEXCEPT;

WATERMARK_RENDERER_EXPORT int32_t
create_diagnostic_preview_frame_v2_from_proxy(const NativePreviewProxyRenderRequest *request,
                                              uint32_t                               use_layers,
                                              NativePreviewFrame                    *output,
                                              NativePreviewDiagnosticsV2            *statistics,
                                              uint32_t statistics_size) WATERMARK_RENDERER_NOEXCEPT;

/// <summary>
/// Validates a raw frame description without taking ownership of it.
/// </summary>
WATERMARK_RENDERER_EXPORT int32_t validate_preview_frame(const NativePreviewFrame *frame)
    WATERMARK_RENDERER_NOEXCEPT;

/// <summary>
/// Gets the native NativePreviewFrame ABI layout for managed conformance tests.
/// </summary>
WATERMARK_RENDERER_EXPORT int32_t get_native_preview_frame_abi_layout(
    NativePreviewFrameAbiLayout *output) WATERMARK_RENDERER_NOEXCEPT;

/// <summary>
/// Gets the native NativePreviewRenderRequest ABI layout for managed
/// conformance tests.
/// </summary>
WATERMARK_RENDERER_EXPORT int32_t get_native_preview_render_request_abi_layout(
    NativePreviewRenderRequestAbiLayout *output) WATERMARK_RENDERER_NOEXCEPT;

/// <summary>
/// Gets the native NativePreviewFileRenderRequest ABI layout for managed
/// conformance tests.
/// </summary>
WATERMARK_RENDERER_EXPORT int32_t get_native_preview_file_render_request_abi_layout(
    NativePreviewFileRenderRequestAbiLayout *output) WATERMARK_RENDERER_NOEXCEPT;

WATERMARK_RENDERER_EXPORT int32_t get_native_preview_proxy_request_abi_layout(
    NativePreviewProxyRequestAbiLayout *output) WATERMARK_RENDERER_NOEXCEPT;

WATERMARK_RENDERER_EXPORT int32_t get_native_preview_proxy_abi_layout(
    NativePreviewProxyAbiLayout *output) WATERMARK_RENDERER_NOEXCEPT;

WATERMARK_RENDERER_EXPORT int32_t get_native_preview_proxy_render_request_abi_layout(
    NativePreviewProxyRenderRequestAbiLayout *output) WATERMARK_RENDERER_NOEXCEPT;

WATERMARK_RENDERER_EXPORT int32_t get_native_preview_proxy_raw_frame_request_abi_layout(
    NativePreviewProxyRawFrameRequestAbiLayout *output) WATERMARK_RENDERER_NOEXCEPT;

/// <summary>
/// Releases the complete ownership object represented by FrameHandle. A null
/// handle is a safe no-op. Passing a stale handle is unsupported.
/// </summary>
WATERMARK_RENDERER_EXPORT void
release_preview_frame(FrameHandle frame_handle) WATERMARK_RENDERER_NOEXCEPT;

/// <summary>
/// Releases the complete Native-owned decoded proxy. A null handle is a safe
/// no-op. Passing a stale handle is unsupported.
/// </summary>
WATERMARK_RENDERER_EXPORT void
release_preview_proxy(PreviewProxyHandle proxy_handle) WATERMARK_RENDERER_NOEXCEPT;

#ifdef __cplusplus
}
#endif

#undef WATERMARK_RENDERER_NOEXCEPT
