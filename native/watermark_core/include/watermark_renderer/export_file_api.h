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

enum NativeExportFileStatus {
    NATIVE_EXPORT_FILE_STATUS_SUCCESS             = 0,
    NATIVE_EXPORT_FILE_STATUS_INVALID_ARGUMENT    = 1,
    NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT    = 2,
    NATIVE_EXPORT_FILE_STATUS_INPUT_FAILED        = 3,
    NATIVE_EXPORT_FILE_STATUS_RENDER_FAILED       = 4,
    NATIVE_EXPORT_FILE_STATUS_ENCODE_FAILED       = 5,
    NATIVE_EXPORT_FILE_STATUS_OUTPUT_EXISTS       = 6,
    NATIVE_EXPORT_FILE_STATUS_OUTPUT_WRITE_FAILED = 7,
    NATIVE_EXPORT_FILE_STATUS_OVERFLOW            = 8,
    NATIVE_EXPORT_FILE_STATUS_ALLOCATION_FAILED   = 9,
    NATIVE_EXPORT_FILE_STATUS_INTERNAL_ERROR      = 10,
};

/// <summary>
/// A synchronous borrowed request for one production export. The JSON is the
/// complete versioned NativeRenderRequest; orientation is normalized before
/// validating its declared input size and rendering its composition.
/// </summary>
typedef struct NativeExportFileRequest {
    uint32_t       orientation;
    const uint8_t *render_request_json_utf8;
    uint64_t       render_request_json_size;
} NativeExportFileRequest;

typedef struct NativeExportFileRequestAbiLayout {
    uint32_t struct_size;
    uint32_t orientation_offset;
    uint32_t render_request_json_utf8_offset;
    uint32_t render_request_json_size_offset;
} NativeExportFileRequestAbiLayout;

/// <summary>
/// Decodes, orientation-normalizes, renders, encodes, and exclusively creates
/// one output file. An existing path is never replaced.
/// </summary>
WATERMARK_RENDERER_EXPORT int32_t export_rendered_file(const NativeExportFileRequest *request)
    WATERMARK_RENDERER_NOEXCEPT;

WATERMARK_RENDERER_EXPORT int32_t get_native_export_file_request_abi_layout(
    NativeExportFileRequestAbiLayout *output) WATERMARK_RENDERER_NOEXCEPT;

#ifdef __cplusplus
}
#endif

#undef WATERMARK_RENDERER_NOEXCEPT
