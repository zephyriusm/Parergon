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

enum NativeDiagnosticLogLevel {
    NATIVE_DIAGNOSTIC_LOG_LEVEL_TRACE    = 0,
    NATIVE_DIAGNOSTIC_LOG_LEVEL_DEBUG    = 1,
    NATIVE_DIAGNOSTIC_LOG_LEVEL_INFO     = 2,
    NATIVE_DIAGNOSTIC_LOG_LEVEL_WARNING  = 3,
    NATIVE_DIAGNOSTIC_LOG_LEVEL_ERROR    = 4,
    NATIVE_DIAGNOSTIC_LOG_LEVEL_CRITICAL = 5,
};

/// Borrowed UTF-8 log sink callback; pointers are valid only for the synchronous call duration.
typedef void (*NativeRendererLogSinkCallback)(uint32_t    level,
                                              const char *category_utf8,
                                              uint32_t    category_size,
                                              const char *message_utf8,
                                              uint32_t    message_size,
                                              uint32_t    native_thread_id);

/// Registers or clears the global log sink callback for watermark_renderer (pass NULL to detach).
WATERMARK_RENDERER_EXPORT void
set_native_renderer_log_sink(NativeRendererLogSinkCallback callback) WATERMARK_RENDERER_NOEXCEPT;

/// Updates the minimum log level for watermark_renderer (0=Trace .. 5=Critical, default 2=Info).
WATERMARK_RENDERER_EXPORT void
set_native_renderer_minimum_log_level(uint32_t minimum_level) WATERMARK_RENDERER_NOEXCEPT;

/// Returns the active minimum log level for watermark_renderer.
WATERMARK_RENDERER_EXPORT uint32_t
get_native_renderer_minimum_log_level(void) WATERMARK_RENDERER_NOEXCEPT;

/// Copies the calling thread's last watermark_renderer UTF-8 error detail into buffer.
/// When buffer == NULL or capacity == 0, returns the full byte length (excluding '\0').
/// Otherwise writes a null-terminated UTF-8 prefix and returns the byte count (excluding '\0').
WATERMARK_RENDERER_EXPORT uint32_t
get_last_native_renderer_error_utf8(char *buffer, uint32_t capacity) WATERMARK_RENDERER_NOEXCEPT;

#ifdef __cplusplus
}
#endif

#undef WATERMARK_RENDERER_NOEXCEPT
