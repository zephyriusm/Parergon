#include "watermark_renderer/diagnostics_api.h"

#include "watermark_core/diagnostics.h"

extern "C" void set_native_renderer_log_sink(NativeRendererLogSinkCallback callback) noexcept
{
    watermark::core::diag::set_log_sink(callback);
}

extern "C" void set_native_renderer_minimum_log_level(uint32_t minimum_level) noexcept
{
    watermark::core::diag::set_minimum_log_level_raw(minimum_level);
}

extern "C" uint32_t get_native_renderer_minimum_log_level(void) noexcept
{
    return static_cast<uint32_t>(watermark::core::diag::get_minimum_log_level());
}

extern "C" uint32_t get_last_native_renderer_error_utf8(char *buffer, uint32_t capacity) noexcept
{
    return watermark::core::diag::copy_last_error_utf8(buffer, capacity);
}
