using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Parergon.App.Models.Diagnostics;
using Parergon.App.Services.Native;

namespace Parergon.App.Services.Diagnostics;

/// <summary>
/// 负责生成人类可读、列宽严格对齐且对用户目录路径脱敏的 <c>.log</c> 文本块。
/// </summary>
public static class DiagnosticLogFormatter
{
    private const string HeaderRule       = "================================================================================";
    private const string ContinuationMark = "    | ";

    private static readonly string LocalAppDataPath =
        NormalizeRootPath(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    private static readonly string UserProfilePath =
        NormalizeRootPath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

    /// <summary>返回固定 5 字符宽的对齐日志级别标识。</summary>
    public static string FormatLevelLabel(DiagnosticSeverity severity) => severity switch
    {
        DiagnosticSeverity.Trace    => "TRACE",
        DiagnosticSeverity.Debug    => "DEBUG",
        DiagnosticSeverity.Info     => "INFO ",
        DiagnosticSeverity.Warning  => "WARN ",
        DiagnosticSeverity.Error    => "ERROR",
        DiagnosticSeverity.Critical => "CRIT ",
        _                           => "INFO ",
    };

    /// <summary>生成进程启动时的三行会话环境头。</summary>
    public static string FormatSessionHeader(
        DiagnosticSeverity initialMinLevel,
        DateTimeOffset? sessionStart = null,
        string? nativeContractLabel = null)
    {
        var now     = (sessionStart ?? DateTimeOffset.Now).ToLocalTime();
        var version = ResolveApplicationVersion();
        var contract = nativeContractLabel ?? ResolveNativeContractVersion();
        var builder = new StringBuilder(256);

        builder.AppendLine(HeaderRule);
        builder.Append("Parergon ")
            .Append(version)
            .Append(" | PID ")
            .Append(Environment.ProcessId.ToString(CultureInfo.InvariantCulture))
            .Append(" | Session Start: ")
            .AppendLine(now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture));
        builder.Append("OS: ")
            .Append(RuntimeInformation.OSDescription.Trim())
            .Append(" (")
            .Append(RuntimeInformation.ProcessArchitecture)
            .Append(") | Runtime: ")
            .Append(RuntimeInformation.FrameworkDescription.Trim())
            .Append(" | Native Contract: ")
            .Append(contract)
            .Append(" | MinLevel: ")
            .AppendLine(FormatLevelLabel(initialMinLevel).Trim());
        builder.AppendLine(HeaderRule);
        return builder.ToString();
    }

    /// <summary>将单条结构化诊断记录格式化为带 <c>    | </c> 续行导引的日志文本（末尾含换行）。</summary>
    public static string FormatEntry(
        DiagnosticEntry entry,
        string? localAppDataOverride = null,
        string? userProfileOverride = null)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var localTime = entry.Timestamp.ToLocalTime();
        var levelTag  = FormatLevelLabel(entry.Severity);
        var threadTag = NormalizeThreadTag(entry.ThreadTag);
        var summary   = SanitizePaths(entry.SingleLineSummary, localAppDataOverride, userProfileOverride);

        var builder = new StringBuilder(256);
        builder.Append(localTime.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
            .Append(" [")
            .Append(levelTag)
            .Append("] [")
            .Append(threadTag)
            .Append("] [")
            .Append(entry.Source)
            .Append("] ")
            .AppendLine(summary);

        if (entry.HasTargetPath)
        {
            builder.Append(ContinuationMark)
                .Append("path: ")
                .AppendLine(SanitizePaths(entry.TargetPath!, localAppDataOverride, userProfileOverride));
        }

        if (entry.HasContextSummary)
        {
            builder.Append(ContinuationMark)
                .Append("context: ")
                .AppendLine(SanitizePaths(entry.ContextSummary!, localAppDataOverride, userProfileOverride));
        }

        if (entry.Details.Count > 0)
        {
            foreach (var detail in entry.Details)
            {
                if (!string.Equals(detail, entry.SingleLineSummary, StringComparison.Ordinal))
                {
                    AppendMultilineContinuation(
                        builder,
                        "detail: " + SanitizePaths(detail, localAppDataOverride, userProfileOverride));
                }
            }
        }

        if (entry.Exception is not null && entry.Category != DiagnosticCategory.InputValidation)
        {
            var chain = DiagnosticStackFormatter.FormatExceptionChain(entry.Exception, includeStackTrace: false);
            AppendMultilineContinuation(
                builder,
                SanitizePaths(chain, localAppDataOverride, userProfileOverride));

            if (!string.IsNullOrWhiteSpace(entry.CompactStackTrace))
            {
                AppendMultilineContinuation(
                    builder,
                    SanitizePaths(entry.CompactStackTrace, localAppDataOverride, userProfileOverride));
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// 将字符串中的本机 <c>LocalApplicationData</c> 与 <c>UserProfile</c> 绝对前缀替换为 <c>%LOCALAPPDATA%</c> 与 <c>~</c>。
    /// </summary>
    public static string SanitizePaths(
        string? text,
        string? localAppDataOverride = null,
        string? userProfileOverride = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        var result       = text;
        var localAppData = NormalizeRootPath(localAppDataOverride ?? LocalAppDataPath);
        if (localAppData.Length > 0)
        {
            result = ReplacePathVariants(result, localAppData, "%LOCALAPPDATA%", comparison);
        }

        var userProfile = NormalizeRootPath(userProfileOverride ?? UserProfilePath);
        if (userProfile.Length > 0)
        {
            result = ReplacePathVariants(result, userProfile, "~", comparison);
        }

        return result;
    }

    private static string ReplacePathVariants(
        string input,
        string rootPath,
        string token,
        StringComparison comparison)
    {
        var backSlash    = rootPath.Replace('/', '\\');
        var forwardSlash = rootPath.Replace('\\', '/');

        var updated = input.Replace(backSlash, token, comparison);
        if (!string.Equals(backSlash, forwardSlash, StringComparison.Ordinal))
        {
            updated = updated.Replace(forwardSlash, token, comparison);
        }

        return updated;
    }

    private static void AppendMultilineContinuation(StringBuilder builder, string block)
    {
        var lines = block.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var line in lines)
        {
            builder.Append(ContinuationMark).AppendLine(line.TrimEnd());
        }
    }

    private static string NormalizeThreadTag(string? raw)
    {
        var trimmed = string.IsNullOrWhiteSpace(raw) ? "UI" : raw.Trim();
        return trimmed.Length >= 6 ? trimmed[..6] : trimmed.PadRight(6);
    }

    private static string NormalizeRootPath(string? path) =>
        string.IsNullOrWhiteSpace(path)
            ? string.Empty
            : path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static string ResolveApplicationVersion()
    {
        var assembly = typeof(DiagnosticLogFormatter).Assembly;
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
               ?? assembly.GetName().Version?.ToString(3)
               ?? "0.0.0";
    }

    private static string ResolveNativeContractVersion()
    {
        try
        {
            return $"v{NativePreviewFrameInterop.GetNativeRenderContractVersion()}";
        }
        catch
        {
            return "unavailable";
        }
    }
}
