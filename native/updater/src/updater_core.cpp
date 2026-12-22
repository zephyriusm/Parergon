#include "updater_core.h"

#include <algorithm>
#include <cctype>
#include <cerrno>
#include <chrono>
#include <cstring>
#include <fstream>
#include <iostream>
#include <limits>
#include <set>
#include <sstream>
#include <thread>
#include <unordered_set>

#ifdef _WIN32
#ifndef NOMINMAX
#define NOMINMAX
#endif
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#else
#include <csignal>
#include <sys/types.h>
#include <unistd.h>
#endif

namespace parergon::updater {
namespace {

using NativeString = std::filesystem::path::string_type;

std::string path_to_utf8(const std::filesystem::path &path)
{
    const std::u8string utf8 = path.u8string();
    return std::string(reinterpret_cast<const char *>(utf8.data()), utf8.size());
}

std::string native_to_utf8(const NativeString &value)
{
    return path_to_utf8(std::filesystem::path(value));
}

std::filesystem::path utf8_to_path(std::string_view utf8)
{
    const auto *begin = reinterpret_cast<const char8_t *>(utf8.data());
    return std::filesystem::path(std::u8string(begin, begin + utf8.size()));
}

std::string canonical_key(std::string_view normalized_relative_path)
{
#ifdef _WIN32
    std::string lowered;
    lowered.reserve(normalized_relative_path.size());
    for (unsigned char ch : normalized_relative_path) {
        lowered.push_back(static_cast<char>(std::tolower(ch)));
    }
    return lowered;
#else
    return std::string(normalized_relative_path);
#endif
}

bool normalize_safe_relative_path(std::string_view raw, std::string &out_normalized)
{
    out_normalized.clear();
    if (raw.empty()) {
        return false;
    }

    // 去除首尾空白及可能的 UTF-8 BOM（已在读行时处理首行 BOM，此处再做防御检查）。
    std::size_t start = 0;
    std::size_t end   = raw.size();
    while (start < end && (raw[start] == '\r' || raw[start] == '\n')) {
        ++start;
    }
    while (end > start && (raw[end - 1] == '\r' || raw[end - 1] == '\n')) {
        --end;
    }
    raw = raw.substr(start, end - start);
    if (raw.empty()) {
        return false;
    }

    std::string normalized;
    normalized.reserve(raw.size());
    for (char ch : raw) {
        if (ch == '\0' || ch == ':') {
            return false;
        }
        normalized.push_back(ch == '\\' ? '/' : ch);
    }

    if (normalized.front() == '/' || normalized.back() == '/') {
        return false;
    }

    std::string rebuilt;
    rebuilt.reserve(normalized.size());
    std::size_t pos = 0;
    while (pos < normalized.size()) {
        const std::size_t slash = normalized.find('/', pos);
        const std::size_t seg_end = (slash == std::string::npos) ? normalized.size() : slash;
        const std::string_view segment(normalized.data() + pos, seg_end - pos);
        if (segment.empty() || segment == "." || segment == "..") {
            return false;
        }
        if (!rebuilt.empty()) {
            rebuilt.push_back('/');
        }
        rebuilt.append(segment);
        if (slash == std::string::npos) {
            break;
        }
        pos = slash + 1;
    }

    if (rebuilt.empty()) {
        return false;
    }

    out_normalized = std::move(rebuilt);
    return true;
}

bool has_symlink_in_relative_chain(const std::filesystem::path &root,
                                   const std::filesystem::path &relative_path)
{
    std::error_code ec;
    const auto root_status = std::filesystem::symlink_status(root, ec);
    if (ec || std::filesystem::is_symlink(root_status)) {
        return true;
    }

    std::filesystem::path current = root;
    for (const auto &part : relative_path) {
        current /= part;
        ec.clear();
        const auto status = std::filesystem::symlink_status(current, ec);
        if (ec) {
            if (!std::filesystem::exists(status)) {
                return false;
            }
            return true;
        }
        if (std::filesystem::is_symlink(status)) {
            return true;
        }
    }

    return false;
}

bool remove_file_with_retries(const std::filesystem::path &path,
                              const std::string           &relative_label,
                              std::string                 &out_warning,
                              int                          max_retries,
                              std::chrono::milliseconds    initial_retry_delay)
{
    std::error_code ec;
    const int       attempts = std::max(1, max_retries);
    auto            delay    = std::max(std::chrono::milliseconds(1), initial_retry_delay);

    for (int attempt = 0; attempt < attempts; ++attempt) {
        ec.clear();
        const bool removed = std::filesystem::remove(path, ec);
        if (!ec) {
            return removed;
        }
        if (!std::filesystem::exists(path, ec) && !ec) {
            return false;
        }

        if (attempt + 1 < attempts) {
            std::this_thread::sleep_for(delay);
            delay = std::min(delay * 2, std::chrono::milliseconds(500));
        }
    }

    std::ostringstream oss;
    oss << "Warning: failed to remove obsolete file '" << relative_label << "': " << ec.message()
        << " (code=" << ec.value() << ")";
    out_warning = oss.str();
    return false;
}

bool ends_with_ascii_icase(std::string_view text, std::string_view suffix)
{
    if (text.size() < suffix.size()) {
        return false;
    }
    const std::size_t offset = text.size() - suffix.size();
    for (std::size_t i = 0; i < suffix.size(); ++i) {
        if (std::tolower(static_cast<unsigned char>(text[offset + i]))
            != std::tolower(static_cast<unsigned char>(suffix[i]))) {
            return false;
        }
    }
    return true;
}

NativeString ascii_flag(const char *ascii)
{
    return NativeString(ascii, ascii + std::strlen(ascii));
}

bool parse_u64(const NativeString &text, std::uint64_t &out_value)
{
    if (text.empty()) {
        return false;
    }

    std::uint64_t value = 0;
    for (const auto ch : text) {
        if (ch < static_cast<NativeString::value_type>('0')
            || ch > static_cast<NativeString::value_type>('9')) {
            return false;
        }

        const auto digit =
            static_cast<std::uint64_t>(ch - static_cast<NativeString::value_type>('0'));
        if (value > (std::numeric_limits<std::uint64_t>::max() - digit) / 10) {
            return false;
        }

        value = value * 10 + digit;
    }

    out_value = value;
    return true;
}

bool parse_u32(const NativeString &text, std::uint32_t &out_value)
{
    std::uint64_t raw = 0;
    if (!parse_u64(text, raw) || raw > std::numeric_limits<std::uint32_t>::max()) {
        return false;
    }

    out_value = static_cast<std::uint32_t>(raw);
    return true;
}

bool copy_file_with_retries(const std::filesystem::path &source,
                            const std::filesystem::path &destination,
                            const std::filesystem::path &relative_path,
                            std::string                 &out_error,
                            int                          max_retries,
                            std::chrono::milliseconds    initial_retry_delay)
{
    std::error_code ec;
    const int       attempts = std::max(1, max_retries);
    auto            delay    = std::max(std::chrono::milliseconds(1), initial_retry_delay);

    for (int attempt = 0; attempt < attempts; ++attempt) {
        ec.clear();
        std::filesystem::copy_file(
            source, destination, std::filesystem::copy_options::overwrite_existing, ec);
        if (!ec) {
            std::error_code perm_ec;
            const auto      src_status = std::filesystem::status(source, perm_ec);
            if (!perm_ec) {
                std::filesystem::permissions(destination,
                                             src_status.permissions(),
                                             std::filesystem::perm_options::replace,
                                             perm_ec);
            }
            return true;
        }

        if (attempt + 1 < attempts) {
            std::this_thread::sleep_for(delay);
            delay = std::min(delay * 2, std::chrono::milliseconds(500));
        }
    }

    std::ostringstream oss;
    oss << "Failed to copy '" << path_to_utf8(relative_path) << "': " << ec.message()
        << " (code=" << ec.value() << ")";
    out_error = oss.str();
    return false;
}

} // namespace

bool parse_arguments(const std::vector<NativeString> &args,
                     UpdaterOptions                  &out_options,
                     std::string                     &out_error)
{
    out_options = UpdaterOptions{};
    out_error.clear();

    const NativeString flag_pid      = ascii_flag("--pid");
    const NativeString flag_staging  = ascii_flag("--staging");
    const NativeString flag_target   = ascii_flag("--target");
    const NativeString flag_launch   = ascii_flag("--launch");
    const NativeString flag_log      = ascii_flag("--log");
    const NativeString flag_manifest = ascii_flag("--manifest");
    const NativeString flag_timeout  = ascii_flag("--wait-timeout-ms");
    const NativeString flag_cleanup  = ascii_flag("--cleanup-staging");

    auto require_value = [&](std::size_t &index, const char *name, NativeString &value) -> bool {
        if (index + 1 >= args.size()) {
            out_error = std::string("Missing value for argument ") + name + ".";
            return false;
        }
        value = args[++index];
        return true;
    };

    for (std::size_t i = 0; i < args.size(); ++i) {
        const NativeString &token = args[i];
        if (token == flag_pid) {
            NativeString raw;
            if (!require_value(i, "--pid", raw) || !parse_u64(raw, out_options.parent_pid)) {
                if (out_error.empty()) {
                    out_error = "Invalid --pid value: " + native_to_utf8(raw);
                }
                return false;
            }
        } else if (token == flag_staging) {
            NativeString raw;
            if (!require_value(i, "--staging", raw) || raw.empty()) {
                if (out_error.empty()) {
                    out_error = "Argument --staging must not be empty.";
                }
                return false;
            }
            out_options.staging_dir = std::filesystem::path(raw);
        } else if (token == flag_target) {
            NativeString raw;
            if (!require_value(i, "--target", raw) || raw.empty()) {
                if (out_error.empty()) {
                    out_error = "Argument --target must not be empty.";
                }
                return false;
            }
            out_options.target_dir = std::filesystem::path(raw);
        } else if (token == flag_launch) {
            NativeString raw;
            if (!require_value(i, "--launch", raw) || raw.empty()) {
                if (out_error.empty()) {
                    out_error = "Argument --launch must not be empty.";
                }
                return false;
            }
            out_options.launch_executable = std::filesystem::path(raw);
        } else if (token == flag_log) {
            NativeString raw;
            if (!require_value(i, "--log", raw) || raw.empty()) {
                if (out_error.empty()) {
                    out_error = "Argument --log must not be empty.";
                }
                return false;
            }
            out_options.log_file = std::filesystem::path(raw);
        } else if (token == flag_manifest) {
            NativeString raw;
            if (!require_value(i, "--manifest", raw) || raw.empty()) {
                if (out_error.empty()) {
                    out_error = "Argument --manifest must not be empty.";
                }
                return false;
            }
            std::string normalized;
            if (!normalize_safe_relative_path(native_to_utf8(raw), normalized)) {
                out_error = "Invalid --manifest relative path: " + native_to_utf8(raw);
                return false;
            }
            out_options.manifest_relative_path = utf8_to_path(normalized);
        } else if (token == flag_timeout) {
            NativeString raw;
            if (!require_value(i, "--wait-timeout-ms", raw)
                || !parse_u32(raw, out_options.wait_timeout_ms)) {
                if (out_error.empty()) {
                    out_error = "Invalid --wait-timeout-ms value: " + native_to_utf8(raw);
                }
                return false;
            }
        } else if (token == flag_cleanup) {
            out_options.cleanup_staging = true;
        } else {
            out_error = "Unknown argument: " + native_to_utf8(token);
            return false;
        }
    }

    if (out_options.staging_dir.empty()) {
        out_error = "Required argument --staging is missing.";
        return false;
    }

    if (out_options.target_dir.empty()) {
        out_error = "Required argument --target is missing.";
        return false;
    }

    return true;
}

bool validate_directories(const UpdaterOptions &options, std::string &out_error)
{
    out_error.clear();
    std::error_code ec;

    if (!std::filesystem::exists(options.staging_dir, ec)
        || !std::filesystem::is_directory(options.staging_dir, ec)) {
        out_error = "Staging directory does not exist: " + path_to_utf8(options.staging_dir);
        return false;
    }

    if (!std::filesystem::exists(options.target_dir, ec)
        || !std::filesystem::is_directory(options.target_dir, ec)) {
        out_error = "Target directory does not exist: " + path_to_utf8(options.target_dir);
        return false;
    }

    const auto canonical_staging = std::filesystem::weakly_canonical(options.staging_dir, ec);
    if (ec) {
        out_error = "Cannot resolve staging directory: " + ec.message();
        return false;
    }

    const auto canonical_target = std::filesystem::weakly_canonical(options.target_dir, ec);
    if (ec) {
        out_error = "Cannot resolve target directory: " + ec.message();
        return false;
    }

    if (canonical_staging == canonical_target) {
        out_error = "Staging directory and target directory must not be identical.";
        return false;
    }

    bool has_regular_file = false;
    for (const auto &entry :
         std::filesystem::recursive_directory_iterator(options.staging_dir, ec)) {
        if (ec) {
            out_error = "Failed to inspect staging directory: " + ec.message();
            return false;
        }
        if (entry.is_regular_file(ec)) {
            has_regular_file = true;
            break;
        }
    }

    if (!has_regular_file) {
        out_error =
            "Staging directory contains no regular files: " + path_to_utf8(options.staging_dir);
        return false;
    }

    return true;
}

bool wait_for_process_exit(std::uint64_t pid, std::uint32_t timeout_ms, std::string &out_error)
{
    out_error.clear();
    if (pid == 0) {
        return true;
    }

#ifdef _WIN32
    if (pid > std::numeric_limits<DWORD>::max()) {
        out_error = "Parent PID exceeds Windows DWORD range.";
        return false;
    }

    const HANDLE process = OpenProcess(SYNCHRONIZE, FALSE, static_cast<DWORD>(pid));
    if (process == nullptr) {
        const DWORD last_error = GetLastError();
        if (last_error == ERROR_INVALID_PARAMETER) {
            return true;
        }
        std::ostringstream oss;
        oss << "OpenProcess failed for PID " << pid << " (error=" << last_error << ").";
        out_error = oss.str();
        return false;
    }

    const DWORD wait_result = WaitForSingleObject(process, timeout_ms);
    const DWORD wait_error  = GetLastError();
    CloseHandle(process);

    if (wait_result == WAIT_OBJECT_0) {
        return true;
    }

    if (wait_result == WAIT_TIMEOUT) {
        std::ostringstream oss;
        oss << "Timed out waiting for parent process PID " << pid << " to exit.";
        out_error = oss.str();
        return false;
    }

    std::ostringstream oss;
    oss << "WaitForSingleObject failed for PID " << pid << " (result=" << wait_result
        << ", error=" << wait_error << ").";
    out_error = oss.str();
    return false;
#else
    if (pid > static_cast<std::uint64_t>(std::numeric_limits<pid_t>::max())) {
        out_error = "Parent PID exceeds POSIX pid_t range.";
        return false;
    }

    const auto deadline = std::chrono::steady_clock::now() + std::chrono::milliseconds(timeout_ms);
    const auto target_pid = static_cast<pid_t>(pid);

    while (true) {
        if (::kill(target_pid, 0) == -1 && errno == ESRCH) {
            return true;
        }
        if (std::chrono::steady_clock::now() >= deadline) {
            std::ostringstream oss;
            oss << "Timed out waiting for parent process PID " << pid << " to exit.";
            out_error = oss.str();
            return false;
        }
        std::this_thread::sleep_for(std::chrono::milliseconds(50));
    }
#endif
}

bool load_manifest_entries(const std::filesystem::path &manifest_file,
                           std::vector<std::string>    &out_entries,
                           std::string                 &out_error)
{
    out_entries.clear();
    out_error.clear();

    std::error_code ec;
    const auto status = std::filesystem::symlink_status(manifest_file, ec);
    if (ec || !std::filesystem::exists(status)) {
        out_error = "Manifest file does not exist: " + path_to_utf8(manifest_file);
        return false;
    }
    if (std::filesystem::is_symlink(status) || !std::filesystem::is_regular_file(status)) {
        out_error = "Manifest path must be a regular non-symlink file: " + path_to_utf8(manifest_file);
        return false;
    }

    std::ifstream stream(manifest_file, std::ios::binary);
    if (!stream.is_open()) {
        out_error = "Cannot open manifest file: " + path_to_utf8(manifest_file);
        return false;
    }

    std::unordered_set<std::string> seen;
    std::string                     line;
    std::size_t                     line_number = 0;
    while (std::getline(stream, line)) {
        ++line_number;
        if (line_number == 1 && line.size() >= 3
            && static_cast<unsigned char>(line[0]) == 0xEF
            && static_cast<unsigned char>(line[1]) == 0xBB
            && static_cast<unsigned char>(line[2]) == 0xBF) {
            line.erase(0, 3);
        }
        while (!line.empty() && (line.back() == '\r' || line.back() == '\n')) {
            line.pop_back();
        }
        if (line.empty() || line[0] == '#') {
            continue;
        }

        std::string normalized;
        if (!normalize_safe_relative_path(line, normalized)) {
            out_error = "Manifest '" + path_to_utf8(manifest_file) + "' contains invalid entry at line "
                        + std::to_string(line_number) + ": " + line;
            out_entries.clear();
            return false;
        }

        const std::string key = canonical_key(normalized);
        if (seen.insert(key).second) {
            out_entries.push_back(std::move(normalized));
        }
    }

    return true;
}

std::vector<std::string> collect_legacy_entries_before_sync(
    const std::filesystem::path &target_dir,
    const std::filesystem::path &staging_dir)
{
    std::vector<std::string> entries;
    std::error_code          ec;
    const auto               legacy_deps = target_dir / "Parergon.deps.json";
    const auto               staging_deps = staging_dir / "Parergon.deps.json";

    // 仅当目标目录存在旧版 Parergon.deps.json 而新包不再包含该文件时，才启用历史无清单兼容清理。
    if (!std::filesystem::is_regular_file(legacy_deps, ec) || ec
        || std::filesystem::exists(staging_deps, ec)) {
        return entries;
    }
    if (has_symlink_in_relative_chain(target_dir, "Parergon.deps.json")) {
        return entries;
    }

    std::unordered_set<std::string> seen;
    auto                            add_if_present = [&](std::string_view raw) {
        std::string normalized;
        if (!normalize_safe_relative_path(raw, normalized)) {
            return;
        }
        const auto rel = utf8_to_path(normalized);
        if (has_symlink_in_relative_chain(target_dir, rel)) {
            return;
        }
        std::error_code file_ec;
        if (!std::filesystem::is_regular_file(target_dir / rel, file_ec) || file_ec) {
            return;
        }
        if (seen.insert(canonical_key(normalized)).second) {
            entries.push_back(std::move(normalized));
        }
    };

    // 1. 已知旧版固定随包文件（不在 deps.json 中的自研与运行库项）。
    constexpr const char *kKnownLegacyFiles[] = {
        "Parergon.deps.json",
        "Parergon.runtimeconfig.json",
        "Parergon.dll",
        "Parergon.pdb",
        "Parergon.Updates.dll",
        "Parergon.Updates.pdb",
        "watermark_renderer.dll",
        "watermark_text_measurement.dll",
        "libwatermark_renderer.so",
        "libwatermark_text_measurement.so",
        "libwatermark_renderer.dylib",
        "libwatermark_text_measurement.dylib",
        "parergon-updater.exe",
        "parergon-updater",
        "createdump.exe",
        "createdump",
        "config/defaults.json",
        "vcruntime140.dll",
        "vcruntime140_1.dll",
        "msvcp140.dll",
        "msvcp140_1.dll",
        "msvcp140_2.dll",
        "msvcp140_atomic_wait.dll",
        "msvcp140_codecvt_ids.dll",
        "concrt140.dll",
        "Assets/Fonts/Inter/LICENSE.txt",
        "Assets/Fonts/NotoSansSC/LICENSE.txt",
        "Assets/Fonts/NotoSerifSC/LICENSE.txt",
        "Assets/Fonts/SourceSerif4/LICENSE.txt",
        "assets/fonts/fonts_conf_readme.md",
        "assets/fonts/NotoSansMath-OFL.txt",
        "assets/logos/logos.schema.json",
    };
    for (const char *candidate : kKnownLegacyFiles) {
        add_if_present(candidate);
    }

    // 2. 从旧版 Parergon.deps.json 提取其声明的托管/原生依赖文件名（仅限安全文件名）。
    std::ifstream stream(legacy_deps, std::ios::binary);
    if (stream.is_open()) {
        const std::string content((std::istreambuf_iterator<char>(stream)),
                                  std::istreambuf_iterator<char>());
        std::size_t pos = 0;
        while (pos < content.size()) {
            const std::size_t quote_start = content.find('"', pos);
            if (quote_start == std::string::npos) {
                break;
            }
            std::size_t cursor = quote_start + 1;
            std::string token;
            while (cursor < content.size() && content[cursor] != '"') {
                if (content[cursor] == '\\' && cursor + 1 < content.size()) {
                    ++cursor;
                }
                token.push_back(content[cursor++]);
            }
            pos = (cursor < content.size()) ? (cursor + 1) : content.size();

            if (!ends_with_ascii_icase(token, ".dll")
                && !ends_with_ascii_icase(token, ".pdb")
                && !ends_with_ascii_icase(token, ".so")
                && !ends_with_ascii_icase(token, ".dylib")
                && !ends_with_ascii_icase(token, ".exe")) {
                continue;
            }

            // deps.json 中多为 "lib/net10.0/Foo.dll" 或 "runtimes/win-x64/native/bar.dll"；
            // 平铺发布到根目录后对应其基名，同时也兼容卫星程序集如 "zh-CN/Parergon.resources.dll"。
            add_if_present(token);
            const std::size_t slash = token.find_last_of("/\\");
            if (slash != std::string::npos && slash + 1 < token.size()) {
                add_if_present(std::string_view(token).substr(slash + 1));
            }
        }
    }

    return entries;
}

PruneReport prune_obsolete_files(const std::filesystem::path    &target_dir,
                                 const std::vector<std::string> &previous_entries,
                                 const std::vector<std::string> &current_entries,
                                 const std::string              &protected_manifest_relative_path,
                                 int                             max_retries,
                                 std::chrono::milliseconds       initial_retry_delay)
{
    PruneReport report;
    if (previous_entries.empty()) {
        return report;
    }

    std::unordered_set<std::string> active_keys;
    active_keys.reserve(current_entries.size() + 1);
    for (const auto &entry : current_entries) {
        std::string normalized;
        if (normalize_safe_relative_path(entry, normalized)) {
            active_keys.insert(canonical_key(normalized));
        }
    }
    if (!protected_manifest_relative_path.empty()) {
        std::string normalized;
        if (normalize_safe_relative_path(protected_manifest_relative_path, normalized)) {
            active_keys.insert(canonical_key(normalized));
        }
    }

    std::set<std::string> candidate_dirs;
    for (const auto &entry : previous_entries) {
        std::string normalized;
        if (!normalize_safe_relative_path(entry, normalized)) {
            report.warnings.push_back("Warning: skipped unsafe previous manifest entry: " + entry);
            continue;
        }
        if (active_keys.find(canonical_key(normalized)) != active_keys.end()) {
            continue;
        }

        const auto rel = utf8_to_path(normalized);
        if (has_symlink_in_relative_chain(target_dir, rel)) {
            report.warnings.push_back(
                "Warning: skipped symbolic-link protected path during cleanup: " + normalized);
            continue;
        }

        const auto      full_path = target_dir / rel;
        std::error_code ec;
        const auto      status = std::filesystem::symlink_status(full_path, ec);
        if (ec || !std::filesystem::exists(status)) {
            continue;
        }
        if (std::filesystem::is_symlink(status) || !std::filesystem::is_regular_file(status)) {
            continue;
        }

        std::string warning;
        if (remove_file_with_retries(
                full_path, normalized, warning, max_retries, initial_retry_delay)) {
            ++report.removed_files;
            std::filesystem::path parent_rel = rel.parent_path();
            while (!parent_rel.empty()) {
                std::string parent_norm;
                if (normalize_safe_relative_path(path_to_utf8(parent_rel), parent_norm)) {
                    candidate_dirs.insert(parent_norm);
                }
                parent_rel = parent_rel.parent_path();
            }
        } else if (!warning.empty()) {
            report.warnings.push_back(std::move(warning));
        }
    }

    // 由深到浅删除已变空的受管父目录，绝不删除 target_dir 自身或任何符号链接目录。
    std::vector<std::string> sorted_dirs(candidate_dirs.begin(), candidate_dirs.end());
    std::sort(sorted_dirs.begin(), sorted_dirs.end(), [](const std::string &a, const std::string &b) {
        const auto depth_a = std::count(a.begin(), a.end(), '/');
        const auto depth_b = std::count(b.begin(), b.end(), '/');
        if (depth_a != depth_b) {
            return depth_a > depth_b;
        }
        return a.size() > b.size();
    });

    for (const auto &dir_norm : sorted_dirs) {
        const auto rel = utf8_to_path(dir_norm);
        if (has_symlink_in_relative_chain(target_dir, rel)) {
            continue;
        }
        const auto      full_dir = target_dir / rel;
        std::error_code ec;
        if (!std::filesystem::is_directory(full_dir, ec) || ec) {
            continue;
        }
        if (!std::filesystem::is_empty(full_dir, ec) || ec) {
            continue;
        }
        if (std::filesystem::remove(full_dir, ec) && !ec) {
            ++report.removed_directories;
        }
    }

    return report;
}

bool sync_staging_to_target(const std::filesystem::path &staging_dir,
                            const std::filesystem::path &target_dir,
                            std::string                 &out_error,
                            int                          max_retries,
                            std::chrono::milliseconds    initial_retry_delay)
{
    out_error.clear();
    std::error_code ec;

    for (const auto &entry : std::filesystem::recursive_directory_iterator(staging_dir, ec)) {
        if (ec) {
            out_error = "Failed to enumerate staging directory: " + ec.message();
            return false;
        }

        const auto relative = std::filesystem::relative(entry.path(), staging_dir, ec);
        if (ec || relative.empty()) {
            out_error = "Failed to compute relative path in staging directory: " + ec.message();
            return false;
        }

        const auto destination = target_dir / relative;
        if (entry.is_directory(ec)) {
            std::filesystem::create_directories(destination, ec);
            if (ec) {
                out_error =
                    "Failed to create directory '" + path_to_utf8(relative) + "': " + ec.message();
                return false;
            }
            continue;
        }

        if (!entry.is_regular_file(ec)) {
            continue;
        }

        const auto parent = destination.parent_path();
        if (!parent.empty()) {
            std::filesystem::create_directories(parent, ec);
            if (ec) {
                out_error = "Failed to create parent directory for '" + path_to_utf8(relative)
                            + "': " + ec.message();
                return false;
            }
        }

        if (!copy_file_with_retries(
                entry.path(), destination, relative, out_error, max_retries, initial_retry_delay)) {
            return false;
        }
    }

    return true;
}

bool launch_detached_process(const std::filesystem::path &executable,
                             const std::filesystem::path &working_dir,
                             std::string                 &out_error)
{
    out_error.clear();
    std::error_code ec;
    if (!std::filesystem::exists(executable, ec)) {
        out_error = "Launch executable does not exist: " + path_to_utf8(executable);
        return false;
    }

#ifdef _WIN32
    std::wstring command_line = L"\"" + executable.wstring() + L"\"";
    STARTUPINFOW startup_info{};
    startup_info.cb = sizeof(startup_info);
    PROCESS_INFORMATION process_info{};

    const std::wstring work_dir_str = working_dir.empty() ? std::wstring() : working_dir.wstring();
    const wchar_t     *work_dir_ptr = work_dir_str.empty() ? nullptr : work_dir_str.c_str();

    const BOOL created = CreateProcessW(executable.c_str(),
                                        command_line.data(),
                                        nullptr,
                                        nullptr,
                                        FALSE,
                                        CREATE_NEW_PROCESS_GROUP | DETACHED_PROCESS,
                                        nullptr,
                                        work_dir_ptr,
                                        &startup_info,
                                        &process_info);
    if (!created) {
        std::ostringstream oss;
        oss << "CreateProcessW failed for '" << path_to_utf8(executable)
            << "' (error=" << GetLastError() << ").";
        out_error = oss.str();
        return false;
    }

    CloseHandle(process_info.hThread);
    CloseHandle(process_info.hProcess);
    return true;
#else
    const pid_t child = ::fork();
    if (child < 0) {
        out_error = std::string("fork() failed: ") + std::strerror(errno);
        return false;
    }

    if (child == 0) {
        ::setsid();
        if (!working_dir.empty()) {
            const int ignored = ::chdir(working_dir.c_str());
            (void)ignored;
        }
        std::string exec_str = executable.string();
        char       *argv[]   = {exec_str.data(), nullptr};
        ::execv(executable.c_str(), argv);
        ::_exit(127);
    }

    return true;
#endif
}

void append_log(const std::filesystem::path &log_file, const std::string &message)
{
    std::cerr << "[parergon-updater] " << message << "\n";
    if (log_file.empty()) {
        return;
    }

    std::error_code ec;
    const auto      parent = log_file.parent_path();
    if (!parent.empty()) {
        std::filesystem::create_directories(parent, ec);
    }

    std::ofstream stream(log_file, std::ios::binary | std::ios::app);
    if (stream.is_open()) {
        stream << message << "\n";
    }
}

int run_updater(const std::vector<NativeString> &args)
{
    UpdaterOptions options;
    std::string    error;

    if (!parse_arguments(args, options, error)) {
        append_log(options.log_file, "Argument error: " + error);
        return 2;
    }

    append_log(options.log_file,
               "Updater started (pid=" + std::to_string(options.parent_pid)
                   + ", staging=" + path_to_utf8(options.staging_dir)
                   + ", target=" + path_to_utf8(options.target_dir) + ").");

    if (!validate_directories(options, error)) {
        append_log(options.log_file, "Validation failed: " + error);
        return 1;
    }

    if (!wait_for_process_exit(options.parent_pid, options.wait_timeout_ms, error)) {
        append_log(options.log_file, "Wait failed: " + error);
        return 1;
    }

    // 在覆写前读取旧版本受管文件清单（或兼容旧版无清单安装），确保新文件全部就位后再精准清理废弃项。
    std::vector<std::string> previous_manifest_entries;
    std::vector<std::string> current_manifest_entries;
    std::string              manifest_rel_utf8;
    bool                     manifest_cleanup_enabled = false;

    if (!options.manifest_relative_path.empty()) {
        manifest_rel_utf8 = path_to_utf8(options.manifest_relative_path);
        const auto staging_manifest = options.staging_dir / options.manifest_relative_path;
        std::error_code manifest_ec;
        if (std::filesystem::exists(staging_manifest, manifest_ec) && !manifest_ec) {
            if (!load_manifest_entries(staging_manifest, current_manifest_entries, error)) {
                append_log(options.log_file, "Manifest error: " + error);
                return 1;
            }
            manifest_cleanup_enabled = true;

            const auto target_manifest = options.target_dir / options.manifest_relative_path;
            if (std::filesystem::exists(target_manifest, manifest_ec) && !manifest_ec) {
                std::string old_manifest_error;
                if (!load_manifest_entries(target_manifest, previous_manifest_entries, old_manifest_error)) {
                    append_log(options.log_file,
                               "Warning: ignoring unreadable previous manifest: " + old_manifest_error);
                    previous_manifest_entries.clear();
                }
            } else {
                previous_manifest_entries =
                    collect_legacy_entries_before_sync(options.target_dir, options.staging_dir);
                if (!previous_manifest_entries.empty()) {
                    append_log(options.log_file,
                               "Detected pre-manifest legacy layout; queued "
                                   + std::to_string(previous_manifest_entries.size())
                                   + " legacy file(s) for post-sync cleanup.");
                }
            }
        }
    }

    if (!sync_staging_to_target(options.staging_dir, options.target_dir, error)) {
        append_log(options.log_file, "Sync failed: " + error);
        return 1;
    }

    if (manifest_cleanup_enabled && !previous_manifest_entries.empty()) {
        const auto report = prune_obsolete_files(
            options.target_dir, previous_manifest_entries, current_manifest_entries, manifest_rel_utf8);
        for (const auto &warning : report.warnings) {
            append_log(options.log_file, warning);
        }
        append_log(options.log_file,
                   "Cleaned obsolete files (files=" + std::to_string(report.removed_files)
                       + ", dirs=" + std::to_string(report.removed_directories) + ").");
    }

    if (options.cleanup_staging) {
        std::error_code cleanup_ec;
        std::filesystem::remove_all(options.staging_dir, cleanup_ec);
        if (cleanup_ec) {
            append_log(options.log_file,
                       "Warning: failed to remove staging directory: " + cleanup_ec.message());
        }
    }

    if (!options.launch_executable.empty()) {
        if (!launch_detached_process(options.launch_executable, options.target_dir, error)) {
            append_log(options.log_file, "Relaunch failed: " + error);
            return 1;
        }
        append_log(options.log_file,
                   "Launched updated executable: " + path_to_utf8(options.launch_executable));
    }

    append_log(options.log_file, "Update sync completed successfully.");
    return 0;
}

} // namespace parergon::updater
