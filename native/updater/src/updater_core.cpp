#include "updater_core.h"

#include <algorithm>
#include <cerrno>
#include <chrono>
#include <cstring>
#include <fstream>
#include <iostream>
#include <limits>
#include <sstream>
#include <thread>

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

    const NativeString flag_pid     = ascii_flag("--pid");
    const NativeString flag_staging = ascii_flag("--staging");
    const NativeString flag_target  = ascii_flag("--target");
    const NativeString flag_launch  = ascii_flag("--launch");
    const NativeString flag_log     = ascii_flag("--log");
    const NativeString flag_timeout = ascii_flag("--wait-timeout-ms");
    const NativeString flag_cleanup = ascii_flag("--cleanup-staging");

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

    if (!sync_staging_to_target(options.staging_dir, options.target_dir, error)) {
        append_log(options.log_file, "Sync failed: " + error);
        return 1;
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
