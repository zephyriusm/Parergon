#include "updater_core.h"

#include <chrono>
#include <cstdlib>
#include <filesystem>
#include <fstream>
#include <iostream>
#include <sstream>
#include <string>
#include <string_view>
#include <vector>

namespace {

using NativeString = std::filesystem::path::string_type;

std::filesystem::path utf8_path(std::string_view utf8)
{
    const auto *begin = reinterpret_cast<const char8_t *>(utf8.data());
    return std::filesystem::path(std::u8string(begin, begin + utf8.size()));
}

NativeString to_native(std::string_view utf8)
{
    return utf8_path(utf8).native();
}

std::string read_text(const std::filesystem::path &path)
{
    std::ifstream      stream(path, std::ios::binary);
    std::ostringstream oss;
    oss << stream.rdbuf();
    return oss.str();
}

void write_text(const std::filesystem::path &path, const std::string &content)
{
    std::filesystem::create_directories(path.parent_path());
    std::ofstream stream(path, std::ios::binary | std::ios::trunc);
    stream.write(content.data(), static_cast<std::streamsize>(content.size()));
}

class TempDirGuard {
public:
    explicit TempDirGuard(const std::string &prefix)
    {
        const auto stamp = std::chrono::steady_clock::now().time_since_epoch().count();
        const auto name  = prefix + "-" + std::to_string(stamp);
        root_ = std::filesystem::temp_directory_path() / std::filesystem::path(to_native(name));
        std::filesystem::create_directories(root_);
    }

    ~TempDirGuard()
    {
        std::error_code ec;
        std::filesystem::remove_all(root_, ec);
    }

    TempDirGuard(const TempDirGuard &)            = delete;
    TempDirGuard &operator=(const TempDirGuard &) = delete;

    const std::filesystem::path &path() const noexcept
    {
        return root_;
    }

private:
    std::filesystem::path root_;
};

#define CHECK(expr)                                                                                \
    do {                                                                                           \
        if (!(expr)) {                                                                             \
            std::cerr << "CHECK FAILED at " << __FILE__ << ":" << __LINE__ << ": " << #expr        \
                      << "\n";                                                                     \
            return false;                                                                          \
        }                                                                                          \
    } while (false)

bool test_parse_arguments_valid_and_invalid()
{
    parergon::updater::UpdaterOptions opts;
    std::string                       err;

    const std::vector<NativeString> valid_args = {
        to_native("--pid"),
        to_native("12345"),
        to_native("--staging"),
        to_native("/tmp/staging"),
        to_native("--target"),
        to_native("/tmp/target"),
        to_native("--launch"),
        to_native("/tmp/target/Parergon"),
        to_native("--log"),
        to_native("/tmp/updater.log"),
        to_native("--wait-timeout-ms"),
        to_native("15000"),
        to_native("--cleanup-staging"),
    };
    CHECK(parergon::updater::parse_arguments(valid_args, opts, err));
    CHECK(opts.parent_pid == 12345);
    CHECK(opts.wait_timeout_ms == 15000);
    CHECK(opts.cleanup_staging);
    CHECK(!opts.staging_dir.empty());
    CHECK(!opts.target_dir.empty());
    CHECK(!opts.launch_executable.empty());
    CHECK(!opts.log_file.empty());

    // 缺少必填项 --target 应被拒绝
    CHECK(!parergon::updater::parse_arguments({to_native("--staging"), to_native("a")}, opts, err));
    // 未知参数应被拒绝
    CHECK(!parergon::updater::parse_arguments({to_native("--staging"),
                                               to_native("a"),
                                               to_native("--target"),
                                               to_native("b"),
                                               to_native("--unknown")},
                                              opts,
                                              err));
    // 非法 --pid 应被拒绝
    CHECK(!parergon::updater::parse_arguments({to_native("--pid"),
                                               to_native("abc"),
                                               to_native("--staging"),
                                               to_native("a"),
                                               to_native("--target"),
                                               to_native("b")},
                                              opts,
                                              err));
    // 缺值参数应被拒绝
    CHECK(!parergon::updater::parse_arguments(
        {to_native("--staging"), to_native("a"), to_native("--target")}, opts, err));

    return true;
}

bool test_validate_directories_rejects_invalid_cases()
{
    TempDirGuard                      root("parergon-updater-validate");
    parergon::updater::UpdaterOptions opts;
    std::string                       err;

    const auto staging = root.path() / "staging";
    const auto target  = root.path() / "target";
    std::filesystem::create_directories(staging);
    std::filesystem::create_directories(target);

    // 1. 空 staging 目录应被拒绝
    opts.staging_dir = staging;
    opts.target_dir  = target;
    CHECK(!parergon::updater::validate_directories(opts, err));

    // 2. 写入文件后，相同目录（staging == target）应被拒绝
    write_text(staging / "Parergon.dll", "v2");
    opts.target_dir = staging;
    CHECK(!parergon::updater::validate_directories(opts, err));

    // 3. 不存在的目录应被拒绝
    opts.target_dir = root.path() / "missing";
    CHECK(!parergon::updater::validate_directories(opts, err));

    // 4. 合法且互异的非空目录通过校验
    opts.target_dir = target;
    CHECK(parergon::updater::validate_directories(opts, err));
    return true;
}

bool test_sync_preserves_extra_files_and_supports_nested_unicode_paths()
{
    TempDirGuard root("parergon-updater-sync");
    const auto   staging = root.path() / std::filesystem::path(u8"暂存 目录");
    const auto   target  = root.path() / std::filesystem::path(u8"目标 安装目录");

    write_text(staging / "Parergon.exe", "new-exe");
    write_text(staging / "templates" / "minimal" / "template.json", "new-template");
    write_text(staging / "assets" / "logos" / "new_brand.svg", "<svg/>");

    write_text(target / "Parergon.exe", "old-exe");
    write_text(target / "templates" / "minimal" / "template.json", "old-template");
    write_text(target / "portable-user-note.txt", "keep-me");

    std::string err;
    CHECK(parergon::updater::wait_for_process_exit(0, 1000, err));
    CHECK(parergon::updater::sync_staging_to_target(
        staging, target, err, 3, std::chrono::milliseconds(10)));

    CHECK(read_text(target / "Parergon.exe") == "new-exe");
    CHECK(read_text(target / "templates" / "minimal" / "template.json") == "new-template");
    CHECK(read_text(target / "assets" / "logos" / "new_brand.svg") == "<svg/>");
    CHECK(read_text(target / "portable-user-note.txt") == "keep-me");
    return true;
}

bool test_executable_end_to_end_invocation()
{
#ifndef PARERGON_UPDATER_EXECUTABLE
    return false;
#else
    TempDirGuard root("parergon-updater-e2e");
    const auto   staging  = root.path() / "staging";
    const auto   target   = root.path() / "target with spaces";
    const auto   log_file = root.path() / "logs" / "updater.log";
    const auto   exe      = std::filesystem::path(to_native(PARERGON_UPDATER_EXECUTABLE));

    CHECK(std::filesystem::exists(exe));

    write_text(staging / "Parergon.dll", "v1.1.0");
    write_text(staging / "config" / "defaults.json", "{\"schemaVersion\":1}");
    write_text(target / "Parergon.dll", "v1.0.0");
    write_text(target / "keep.txt", "untouched");

#ifdef _WIN32
    const std::wstring cmd = L"\"\"" + exe.wstring() + L"\" --pid 0 --staging \""
                             + staging.wstring() + L"\" --target \"" + target.wstring()
                             + L"\" --cleanup-staging --log \"" + log_file.wstring() + L"\"\"";
    const int exit_code = _wsystem(cmd.c_str());
#else
    const std::string cmd = "\"" + exe.string() + "\" --pid 0 --staging \"" + staging.string()
                            + "\" --target \"" + target.string() + "\" --cleanup-staging --log \""
                            + log_file.string() + "\"";
    const int exit_code = std::system(cmd.c_str());
#endif

    CHECK(exit_code == 0);
    CHECK(read_text(target / "Parergon.dll") == "v1.1.0");
    CHECK(read_text(target / "config" / "defaults.json") == "{\"schemaVersion\":1}");
    CHECK(read_text(target / "keep.txt") == "untouched");
    CHECK(!std::filesystem::exists(staging));
    CHECK(std::filesystem::exists(log_file));
    CHECK(read_text(log_file).find("Update sync completed successfully.") != std::string::npos);
    return true;
#endif
}

} // namespace

int main()
{
    if (!test_parse_arguments_valid_and_invalid()) {
        return 1;
    }
    if (!test_validate_directories_rejects_invalid_cases()) {
        return 1;
    }
    if (!test_sync_preserves_extra_files_and_supports_nested_unicode_paths()) {
        return 1;
    }
    if (!test_executable_end_to_end_invocation()) {
        return 1;
    }
    std::cout << "All parergon_updater_tests passed.\n";
    return 0;
}
