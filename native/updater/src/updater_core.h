#pragma once

#include <chrono>
#include <cstdint>
#include <filesystem>
#include <string>
#include <vector>

namespace parergon::updater {

/// <summary>轻量原生更新器的运行参数。</summary>
struct UpdaterOptions {
    std::uint64_t         parent_pid = 0;
    std::filesystem::path staging_dir;
    std::filesystem::path target_dir;
    std::filesystem::path launch_executable;
    std::filesystem::path log_file;
    std::filesystem::path manifest_relative_path;
    std::uint32_t         wait_timeout_ms = 30000;
    bool                  cleanup_staging = false;
};

/// <summary>清单清理阶段统计结果。</summary>
struct PruneReport {
    std::size_t              removed_files       = 0;
    std::size_t              removed_directories = 0;
    std::vector<std::string> warnings;
};

/// <summary>解析不含 argv[0] 的命令行参数列表，保留平台原生 Unicode 路径。</summary>
bool parse_arguments(const std::vector<std::filesystem::path::string_type> &args,
                     UpdaterOptions                                        &out_options,
                     std::string                                           &out_error);

/// <summary>校验暂存目录与目标目录存在、互异且包含可同步文件。</summary>
bool validate_directories(const UpdaterOptions &options, std::string &out_error);

/// <summary>等待指定父进程退出；pid 为 0 时直接返回成功。</summary>
bool wait_for_process_exit(std::uint64_t pid, std::uint32_t timeout_ms, std::string &out_error);

/// <summary>从 UTF-8 清单文件读取并规范化受管相对路径列表。</summary>
bool load_manifest_entries(const std::filesystem::path &manifest_file,
                           std::vector<std::string>    &out_entries,
                           std::string                 &out_error);

/// <summary>从历史无清单安装目录（存在 Parergon.deps.json）收集可安全清理的旧版受管相对路径。</summary>
std::vector<std::string> collect_legacy_entries_before_sync(
    const std::filesystem::path &target_dir,
    const std::filesystem::path &staging_dir);

/// <summary>按新旧清单差集删除目标目录中已废弃的受管文件并裁剪空目录，不触碰用户自有文件与符号链接。</summary>
PruneReport prune_obsolete_files(
    const std::filesystem::path    &target_dir,
    const std::vector<std::string> &previous_entries,
    const std::vector<std::string> &current_entries,
    const std::string              &protected_manifest_relative_path = {},
    int                             max_retries                      = 5,
    std::chrono::milliseconds       initial_retry_delay              = std::chrono::milliseconds(50));

/// <summary>将暂存目录中的常规文件覆盖同步到目标目录，不删除目标目录的既有非重叠文件。</summary>
bool sync_staging_to_target(
    const std::filesystem::path &staging_dir,
    const std::filesystem::path &target_dir,
    std::string                 &out_error,
    int                          max_retries         = 15,
    std::chrono::milliseconds    initial_retry_delay = std::chrono::milliseconds(100));

/// <summary>以分离进程方式拉起更新后的应用程序。</summary>
bool launch_detached_process(const std::filesystem::path &executable,
                             const std::filesystem::path &working_dir,
                             std::string                 &out_error);

/// <summary>输出日志到标准错误流，并在提供日志路径时追加写入 UTF-8 文件。</summary>
void append_log(const std::filesystem::path &log_file, const std::string &message);

/// <summary>以标准退出码（0 成功、1 运行失败、2 参数错误）执行完整更新流程。</summary>
int run_updater(const std::vector<std::filesystem::path::string_type> &args);

} // namespace parergon::updater
