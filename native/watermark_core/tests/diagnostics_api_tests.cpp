#include <array>
#include <cstdint>
#include <cstring>
#include <iostream>
#include <string>
#include <string_view>
#include <vector>

#include "watermark_core/diagnostics.h"
#include "watermark_core/text_measurement_api.h"
#include "watermark_renderer/diagnostics_api.h"
#include "watermark_renderer/export_file_api.h"
#include "watermark_renderer/preview_frame_api.h"

namespace {

struct CapturedLog {
    std::uint32_t level     = 0;
    std::string   category  = {};
    std::string   message   = {};
    std::uint32_t thread_id = 0;
};

std::vector<CapturedLog> *g_captured_logs = nullptr;

void record_sink_callback(std::uint32_t level,
                          const char   *category_utf8,
                          std::uint32_t category_size,
                          const char   *message_utf8,
                          std::uint32_t message_size,
                          std::uint32_t native_thread_id)
{
    if (g_captured_logs == nullptr) {
        return;
    }

    g_captured_logs->push_back(CapturedLog{
        .level     = level,
        .category  = std::string(category_utf8, category_size),
        .message   = std::string(message_utf8, message_size),
        .thread_id = native_thread_id,
    });
}

[[nodiscard]] std::string read_renderer_last_error()
{
    const auto required = get_last_native_renderer_error_utf8(nullptr, 0);
    if (required == 0U) {
        return {};
    }

    std::string buffer(required + 1U, '\0');
    const auto  written =
        get_last_native_renderer_error_utf8(buffer.data(), static_cast<std::uint32_t>(buffer.size()));
    buffer.resize(written);
    return buffer;
}

[[nodiscard]] bool filters_by_minimum_level_and_captures_renderer_errors()
{
    std::vector<CapturedLog> captured;
    g_captured_logs = &captured;

    set_native_renderer_minimum_log_level(NATIVE_DIAGNOSTIC_LOG_LEVEL_INFO);
    set_native_renderer_log_sink(&record_sink_callback);

    // 1. Info 级别下成功创建测试帧不应产生 Debug 噪音，且清空残留错误
    NativePreviewFrame ok_frame{};
    if (create_test_frame(2U, 2U, 0U, &ok_frame) != PREVIEW_FRAME_STATUS_SUCCESS) {
        set_native_renderer_log_sink(nullptr);
        g_captured_logs = nullptr;
        return false;
    }
    release_preview_frame(ok_frame.frame_handle);

    if (!captured.empty() || !read_renderer_last_error().empty()) {
        set_native_renderer_log_sink(nullptr);
        g_captured_logs = nullptr;
        return false;
    }

    // 2. 触发文件解码失败：应写入精确 last_error 并回调上报 Error 日志与非零线程 ID
    constexpr std::string_view k_missing_path = "__nonexistent_diagnostic_probe__.jpg";
    constexpr std::string_view k_minimal_json = "{}";
    const NativePreviewFileRenderRequest bad_file_request{
        .source_image_format   = PREVIEW_SOURCE_IMAGE_FORMAT_JPEG,
        .source_path_utf8      = reinterpret_cast<const std::uint8_t *>(k_missing_path.data()),
        .source_path_size      = k_missing_path.size(),
        .composition_json_utf8 = reinterpret_cast<const std::uint8_t *>(k_minimal_json.data()),
        .composition_json_size = k_minimal_json.size(),
    };
    NativePreviewFrame failed_frame{};
    const auto         file_status = create_preview_frame_from_file(&bad_file_request, &failed_frame);
    const auto         last_err    = read_renderer_last_error();
    if (file_status == PREVIEW_FRAME_STATUS_SUCCESS
        || last_err.find("JPEG") == std::string::npos
        || captured.size() != 1U
        || captured[0].level != NATIVE_DIAGNOSTIC_LOG_LEVEL_ERROR
        || captured[0].category != "Native.Decode"
        || captured[0].thread_id == 0U) {
        set_native_renderer_log_sink(nullptr);
        g_captured_logs = nullptr;
        return false;
    }

    // 3. 下一次成功的 ABI 调用必须清空当前线程的 last_error
    NativePreviewFrame reset_frame{};
    if (create_test_frame(1U, 1U, 0U, &reset_frame) != PREVIEW_FRAME_STATUS_SUCCESS) {
        set_native_renderer_log_sink(nullptr);
        g_captured_logs = nullptr;
        return false;
    }
    release_preview_frame(reset_frame.frame_handle);
    if (!read_renderer_last_error().empty()) {
        set_native_renderer_log_sink(nullptr);
        g_captured_logs = nullptr;
        return false;
    }

    // 4. 触发导出契约 JSON 语法/字段失败：应保留精确 JSON Path 错误详情
    constexpr std::string_view k_bad_export_json = R"({"contractVersion":999999})";
    const NativeExportFileRequest bad_export{
        .orientation              = PREVIEW_IMAGE_ORIENTATION_NORMAL,
        .render_request_json_utf8 = reinterpret_cast<const std::uint8_t *>(k_bad_export_json.data()),
        .render_request_json_size = k_bad_export_json.size(),
    };
    if (export_rendered_file(&bad_export) != NATIVE_EXPORT_FILE_STATUS_INVALID_CONTRACT) {
        set_native_renderer_log_sink(nullptr);
        g_captured_logs = nullptr;
        return false;
    }
    const auto contract_err = read_renderer_last_error();
    if (contract_err.empty() || captured.size() != 2U
        || captured[1].category != "Native.Contract") {
        set_native_renderer_log_sink(nullptr);
        g_captured_logs = nullptr;
        return false;
    }

    set_native_renderer_log_sink(nullptr);
    set_native_renderer_minimum_log_level(NATIVE_DIAGNOSTIC_LOG_LEVEL_INFO);
    g_captured_logs = nullptr;
    return true;
}

[[nodiscard]] bool truncates_utf8_last_error_on_codepoint_boundaries()
{
    namespace diag = watermark::core::diag;

    // "错" (3 bytes: E9 94 99) + "误" (3 bytes: E8 AF AF) = 6 bytes UTF-8
    const std::string utf8_text = "\xE9\x94\x99\xE8\xAF\xAF";
    diag::set_last_error(utf8_text);

    if (diag::copy_last_error_utf8(nullptr, 0U) != 6U) {
        return false;
    }

    // 容量 5（最多容纳 4 字节内容 + '\0'）：不能把第二个汉字截成 1 个残缺前导字节，应精确截断在 3 字节处
    std::array<char, 5> small_buf{};
    const auto          written =
        diag::copy_last_error_utf8(small_buf.data(), static_cast<std::uint32_t>(small_buf.size()));
    if (written != 3U || std::string_view(small_buf.data(), written) != "\xE9\x94\x99"
        || small_buf[3] != '\0') {
        return false;
    }

    diag::clear_last_error();
    return true;
}

[[nodiscard]] bool captures_text_measurement_sink_and_last_error()
{
    std::vector<CapturedLog> captured;
    g_captured_logs = &captured;

    watermark_set_text_minimum_log_level(NATIVE_DIAGNOSTIC_LOG_LEVEL_INFO);
    watermark_set_text_log_sink(&record_sink_callback);

    watermark::core::NativeTextMeasurement measurement{};
    const auto status = watermark_measure_text_styled_v3_utf8(
        "__missing_font_probe__.ttf", 0, 0, 0, "Parergon", 24.0, &measurement);

    std::array<char, 512> error_buf{};
    const auto            written =
        watermark_get_last_text_error_utf8(error_buf.data(), static_cast<std::uint32_t>(error_buf.size()));

    watermark_set_text_log_sink(nullptr);
    g_captured_logs = nullptr;

    return status == static_cast<std::int32_t>(watermark::core::NativeTextMeasurementStatus::MeasurementFailed)
           && written > 0U
           && captured.size() == 1U
           && captured[0].level == NATIVE_DIAGNOSTIC_LOG_LEVEL_ERROR
           && captured[0].category == "Native.Text";
}

} // namespace

int main()
{
    if (!filters_by_minimum_level_and_captures_renderer_errors()) {
        std::cerr << "Renderer diagnostics sink or last-error check failed.\n";
        return 1;
    }
    if (!truncates_utf8_last_error_on_codepoint_boundaries()) {
        std::cerr << "UTF-8 boundary truncation check failed.\n";
        return 1;
    }
    if (!captures_text_measurement_sink_and_last_error()) {
        std::cerr << "Text measurement diagnostics sink check failed.\n";
        return 1;
    }

    return 0;
}
