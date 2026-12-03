#pragma once

#include <cstdint>
#include <string_view>

namespace watermark::core::diag {

/// Native log severity aligned 1:1 with Managed DiagnosticSeverity (0..5).
enum class LogLevel : std::uint32_t {
    Trace    = 0,
    Debug    = 1,
    Info     = 2,
    Warning  = 3,
    Error    = 4,
    Critical = 5,
};

/// Borrowed UTF-8 log sink callback across the C ABI boundary. All string
/// pointers remain valid only until this synchronous callback returns.
using NativeLogSinkCallback = void (*)(std::uint32_t level,
                                       const char   *category_utf8,
                                       std::uint32_t category_size,
                                       const char   *message_utf8,
                                       std::uint32_t message_size,
                                       std::uint32_t native_thread_id);

/// Registers or clears the active log sink callback for this module instance.
void set_log_sink(NativeLogSinkCallback callback) noexcept;

/// Returns the currently registered log sink callback.
[[nodiscard]] NativeLogSinkCallback get_log_sink() noexcept;

/// Updates the minimum log level threshold for this module instance.
void set_minimum_log_level(LogLevel level) noexcept;

/// Updates the minimum log level from an untrusted C ABI integer (clamped to Critical).
void set_minimum_log_level_raw(std::uint32_t raw_level) noexcept;

/// Returns the active minimum log level threshold.
[[nodiscard]] LogLevel get_minimum_log_level() noexcept;

/// Lock-free hot-path guard: returns true only when a sink is registered and level >= minimum.
[[nodiscard]] bool is_enabled(LogLevel level) noexcept;

/// Returns a compact cached OS/native thread identifier with zero repeated syscall cost.
[[nodiscard]] std::uint32_t current_thread_id() noexcept;

/// Emits one log message to the registered sink without throwing or allocating when disabled.
void emit(LogLevel level, std::string_view category, std::string_view message) noexcept;

/// Clears the calling thread's last native error buffer on public C ABI entry.
void clear_last_error() noexcept;

/// Stores the calling thread's most recent failure detail in UTF-8.
void set_last_error(std::string_view message) noexcept;

/// Returns a borrowed view of the calling thread's last recorded error message.
[[nodiscard]] std::string_view last_error() noexcept;

/// Stores the failure message in thread-local storage and emits an Error log entry.
void report_error(std::string_view category, std::string_view message) noexcept;

/// Emits a Warning log entry and optionally records the message as the thread's last error.
void report_warning(std::string_view category,
                    std::string_view message,
                    bool             record_as_last_error = false) noexcept;

/// Copies the calling thread's last error into a caller-provided UTF-8 buffer without
/// splitting multi-byte code points:
/// - When buffer == nullptr or capacity == 0, returns the full UTF-8 byte length (excluding '\0');
/// - Otherwise writes up to capacity - 1 valid UTF-8 bytes plus '\0' and returns bytes written.
std::uint32_t copy_last_error_utf8(char *buffer, std::uint32_t capacity) noexcept;

} // namespace watermark::core::diag
