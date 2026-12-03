#include "watermark_core/diagnostics.h"

#include <algorithm>
#include <atomic>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <functional>
#include <limits>
#include <string>
#include <thread>

#if defined(_WIN32)
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#elif defined(__APPLE__)
#include <pthread.h>
#endif

namespace watermark::core::diag {

namespace {

constexpr std::size_t k_max_retained_error_capacity = 16384U;

std::atomic<std::uint32_t>         g_minimum_level{static_cast<std::uint32_t>(LogLevel::Info)};
std::atomic<NativeLogSinkCallback> g_log_sink{nullptr};

thread_local std::string t_last_error;

[[nodiscard]] std::uint32_t clamp_raw_level(std::uint32_t raw_level) noexcept
{
    constexpr auto max_level = static_cast<std::uint32_t>(LogLevel::Critical);
    return raw_level > max_level ? max_level : raw_level;
}

[[nodiscard]] std::uint32_t resolve_os_thread_id() noexcept
{
#if defined(_WIN32)
    return static_cast<std::uint32_t>(::GetCurrentThreadId());
#elif defined(__APPLE__)
    std::uint64_t tid = 0;
    if (pthread_threadid_np(nullptr, &tid) == 0 && tid != 0) {
        return static_cast<std::uint32_t>(tid & 0xFFFFFFFFULL);
    }
    const auto hashed = std::hash<std::thread::id>{}(std::this_thread::get_id());
    return static_cast<std::uint32_t>((hashed & 0xFFFFFFFFULL) == 0 ? 1U : (hashed & 0xFFFFFFFFULL));
#else
    const auto hashed = std::hash<std::thread::id>{}(std::this_thread::get_id());
    const auto folded = static_cast<std::uint32_t>(hashed ^ (hashed >> 32U));
    return folded == 0U ? 1U : folded;
#endif
}

[[nodiscard]] std::size_t utf8_sequence_length(unsigned char lead_byte) noexcept
{
    if (lead_byte < 0x80U) {
        return 1U;
    }
    if ((lead_byte & 0xE0U) == 0xC0U) {
        return 2U;
    }
    if ((lead_byte & 0xF0U) == 0xE0U) {
        return 3U;
    }
    if ((lead_byte & 0xF8U) == 0xF0U) {
        return 4U;
    }
    return 1U;
}

/// 计算在不截断多字节 UTF-8 码点前提下可安全拷贝的最大字节长度。
[[nodiscard]] std::size_t utf8_safe_prefix_length(std::string_view text,
                                                  std::size_t      max_bytes) noexcept
{
    if (text.size() <= max_bytes) {
        return text.size();
    }
    if (max_bytes == 0U) {
        return 0U;
    }

    std::size_t lead_pos = max_bytes;
    std::size_t stepped  = 0U;
    while (lead_pos > 0U && stepped < 4U) {
        --lead_pos;
        ++stepped;
        const auto byte = static_cast<unsigned char>(text[lead_pos]);
        if ((byte & 0xC0U) != 0x80U) {
            const auto expected_len = utf8_sequence_length(byte);
            return (lead_pos + expected_len <= max_bytes) ? max_bytes : lead_pos;
        }
    }

    return max_bytes;
}

[[nodiscard]] std::uint32_t clamp_to_u32(std::size_t value) noexcept
{
    constexpr auto max_u32 = static_cast<std::size_t>(std::numeric_limits<std::uint32_t>::max());
    return static_cast<std::uint32_t>(std::min(value, max_u32));
}

} // namespace

void set_log_sink(NativeLogSinkCallback callback) noexcept
{
    g_log_sink.store(callback, std::memory_order_release);
}

NativeLogSinkCallback get_log_sink() noexcept
{
    return g_log_sink.load(std::memory_order_acquire);
}

void set_minimum_log_level(LogLevel level) noexcept
{
    set_minimum_log_level_raw(static_cast<std::uint32_t>(level));
}

void set_minimum_log_level_raw(std::uint32_t raw_level) noexcept
{
    g_minimum_level.store(clamp_raw_level(raw_level), std::memory_order_relaxed);
}

LogLevel get_minimum_log_level() noexcept
{
    return static_cast<LogLevel>(g_minimum_level.load(std::memory_order_relaxed));
}

bool is_enabled(LogLevel level) noexcept
{
    if (static_cast<std::uint32_t>(level) < g_minimum_level.load(std::memory_order_relaxed)) {
        return false;
    }

    return g_log_sink.load(std::memory_order_relaxed) != nullptr;
}

std::uint32_t current_thread_id() noexcept
{
    thread_local const std::uint32_t cached_id = resolve_os_thread_id();
    return cached_id;
}

void emit(LogLevel level, std::string_view category, std::string_view message) noexcept
{
    const auto raw_level = static_cast<std::uint32_t>(level);
    if (raw_level < g_minimum_level.load(std::memory_order_relaxed)) {
        return;
    }

    const auto sink = g_log_sink.load(std::memory_order_acquire);
    if (sink == nullptr || message.empty()) {
        return;
    }

    static constexpr char k_default_category[] = "Native";
    const char *const     category_ptr  = category.empty() ? k_default_category : category.data();
    const std::uint32_t   category_size = category.empty()
                                              ? static_cast<std::uint32_t>(sizeof(k_default_category) - 1U)
                                              : clamp_to_u32(category.size());
    const char *const     message_ptr   = message.data();
    const std::uint32_t   message_size  = clamp_to_u32(message.size());

    try {
        sink(raw_level, category_ptr, category_size, message_ptr, message_size, current_thread_id());
    } catch (...) {
        // 严禁任何回调异常跨越原生诊断边界传播。
    }
}

void clear_last_error() noexcept
{
    t_last_error.clear();
    if (t_last_error.capacity() > k_max_retained_error_capacity) {
        try {
            t_last_error.shrink_to_fit();
        } catch (...) {
        }
    }
}

void set_last_error(std::string_view message) noexcept
{
    if (message.empty()) {
        clear_last_error();
        return;
    }

    try {
        t_last_error.assign(message.data(), message.size());
    } catch (...) {
        // 内存极端耗尽时保持静默，由外层状态码向调用方报告 AllocationFailed。
    }
}

std::string_view last_error() noexcept
{
    return t_last_error;
}

void report_error(std::string_view category, std::string_view message) noexcept
{
    set_last_error(message);
    emit(LogLevel::Error, category, message);
}

void report_warning(std::string_view category,
                    std::string_view message,
                    bool             record_as_last_error) noexcept
{
    if (record_as_last_error) {
        set_last_error(message);
    }
    emit(LogLevel::Warning, category, message);
}

std::uint32_t copy_last_error_utf8(char *buffer, std::uint32_t capacity) noexcept
{
    const std::string_view current = t_last_error;
    if (buffer == nullptr || capacity == 0U) {
        return clamp_to_u32(current.size());
    }

    if (current.empty() || capacity == 1U) {
        buffer[0] = '\0';
        return 0U;
    }

    const auto copy_len = utf8_safe_prefix_length(current, static_cast<std::size_t>(capacity - 1U));
    if (copy_len > 0U) {
        std::memcpy(buffer, current.data(), copy_len);
    }
    buffer[copy_len] = '\0';
    return clamp_to_u32(copy_len);
}

} // namespace watermark::core::diag
