using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Parergon.App.Models.Diagnostics;

/// <summary>
/// 结构化诊断记录：统一承载状态栏单行摘要、浮层详情、剪贴板排障报告及后端日志载荷。
/// </summary>
public sealed record DiagnosticEntry
{
    private static Func<bool>? _uiThreadAccessProbe;

    /// <summary>
    /// 注册或替换宿主环境的 UI 线程判定探针，并返回先前的探针以便测试作用域恢复。
    /// </summary>
    public static Func<bool>? ConfigureUiThreadProbe(Func<bool>? isUiThread) =>
        Interlocked.Exchange(ref _uiThreadAccessProbe, isUiThread);

    public DiagnosticEntry(
        DiagnosticSeverity severity,
        DiagnosticCategory category,
        string source,
        string userSummary,
        string? targetPath = null,
        string? controlName = null,
        string? contextSummary = null,
        IReadOnlyList<string>? details = null,
        Exception? exception = null,
        DateTimeOffset? timestamp = null,
        string? threadTag = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        Source         = source.Trim();
        Severity       = severity;
        Category       = category;
        UserSummary    = (userSummary ?? string.Empty).Trim();
        ControlName    = string.IsNullOrWhiteSpace(controlName) ? null : controlName.Trim();
        ContextSummary = string.IsNullOrWhiteSpace(contextSummary) ? null : contextSummary.Trim();
        Exception      = exception;
        Timestamp      = timestamp ?? DateTimeOffset.Now;
        ThreadTag      = string.IsNullOrWhiteSpace(threadTag) ? CaptureCurrentThreadTag() : threadTag.Trim();
        Details        = NormalizeDetails(details);
        TargetPath = NormalizeTargetPath(targetPath)
                     ?? ExtractTargetPath(exception, UserSummary, Details);
        CompactStackTrace = category == DiagnosticCategory.InputValidation
            ? null
            : DiagnosticStackFormatter.FormatCompactStackTrace(exception);
        SingleLineSummary = BuildSingleLineSummary(UserSummary);
        TechnicalReport   = BuildTechnicalReport();
    }

    public DateTimeOffset Timestamp
    {
        get;
    }

    public string ThreadTag
    {
        get;
    }

    public DiagnosticSeverity Severity
    {
        get;
    }

    public DiagnosticCategory Category
    {
        get;
    }

    public string Source
    {
        get;
    }

    public string UserSummary
    {
        get;
    }

    public string SingleLineSummary
    {
        get;
    }

    public string? TargetPath
    {
        get;
    }

    public string? ControlName
    {
        get;
    }

    public string? ContextSummary
    {
        get;
    }

    public IReadOnlyList<string> Details
    {
        get;
    }

    public Exception? Exception
    {
        get;
    }

    public string? CompactStackTrace
    {
        get;
    }

    public string TechnicalReport
    {
        get;
    }

    public bool   HasTargetPath => !string.IsNullOrWhiteSpace(TargetPath);
    public bool   HasContextSummary => !string.IsNullOrWhiteSpace(ContextSummary);
    public bool   HasTechnicalReport => !string.IsNullOrWhiteSpace(TechnicalReport);
    public bool   IsErrorTone => Severity >= DiagnosticSeverity.Error || Category == DiagnosticCategory.InputValidation;
    public bool   IsWarningTone => !IsErrorTone && Severity == DiagnosticSeverity.Warning;
    public string FormattedTime => Timestamp.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>
    /// 生成一键复制的剪贴板排障文本：输入校验保持精炼，真实运行异常附带路径、上下文与精简异常栈。
    /// </summary>
    public string ToClipboardText()
    {
        if (Category == DiagnosticCategory.InputValidation && Exception is null)
        {
            return FormatValidationClipboardText();
        }

        if (Category == DiagnosticCategory.InputValidation && CompactStackTrace is null && Details.Count == 0)
        {
            return FormatValidationClipboardText();
        }

        var builder = new StringBuilder();
        builder.Append('[')
            .Append(Severity)
            .Append("] ")
            .Append(Source)
            .Append(" (")
            .Append(Timestamp.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture))
            .AppendLine(")");

        builder.Append("Summary: ").AppendLine(UserSummary);

        if (HasTargetPath)
        {
            builder.Append("Path: ").AppendLine(TargetPath);
        }

        if (!string.IsNullOrWhiteSpace(ControlName))
        {
            builder.Append("Control: ").AppendLine(ControlName);
        }

        if (HasContextSummary)
        {
            builder.Append("Context: ").AppendLine(ContextSummary);
        }

        if (Details.Count > 0)
        {
            builder.AppendLine("Details:");
            foreach (var item in Details)
            {
                builder.Append("  - ").AppendLine(item);
            }
        }

        if (Exception is not null)
        {
            builder.Append("Exception: ")
                .AppendLine(DiagnosticStackFormatter.FormatExceptionChain(Exception, includeStackTrace: false));

            if (!string.IsNullOrWhiteSpace(CompactStackTrace))
            {
                builder.AppendLine("StackTrace:");
                builder.AppendLine(CompactStackTrace);
            }
        }

        return builder.ToString().TrimEnd();
    }

    private string FormatValidationClipboardText()
    {
        var builder = new StringBuilder();
        builder.AppendLine(UserSummary);
        if (HasTargetPath)
        {
            builder.Append("Path: ").AppendLine(TargetPath);
        }
        else if (!string.IsNullOrWhiteSpace(ControlName))
        {
            builder.Append("Field: ").AppendLine(ControlName);
        }

        return builder.ToString().TrimEnd();
    }

    private string BuildTechnicalReport()
    {
        var builder = new StringBuilder();

        if (Details.Count > 0)
        {
            foreach (var item in Details)
            {
                if (!string.Equals(item, UserSummary, StringComparison.Ordinal))
                {
                    builder.Append("• ").AppendLine(item);
                }
            }
        }

        if (Exception is not null && Category != DiagnosticCategory.InputValidation)
        {
            if (builder.Length > 0)
            {
                builder.AppendLine();
            }

            builder.AppendLine(DiagnosticStackFormatter.FormatExceptionChain(Exception, includeStackTrace: false));
            if (!string.IsNullOrWhiteSpace(CompactStackTrace))
            {
                builder.AppendLine(CompactStackTrace);
            }
        }

        return builder.ToString().TrimEnd();
    }

    private static IReadOnlyList<string> NormalizeDetails(IReadOnlyList<string>? details)
    {
        if (details is null || details.Count == 0)
        {
            return [];
        }

        var normalized = new List<string>(details.Count);
        foreach (var item in details)
        {
            if (!string.IsNullOrWhiteSpace(item))
            {
                var trimmed = item.Trim();
                if (!normalized.Contains(trimmed, StringComparer.Ordinal))
                {
                    normalized.Add(trimmed);
                }
            }
        }

        return normalized;
    }

    private static string BuildSingleLineSummary(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var parts = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length switch
        {
            0 => string.Empty,
            1 => parts[0],
            _ => string.Join(" · ", parts),
        };
    }

    private static string? NormalizeTargetPath(string? targetPath) =>
        string.IsNullOrWhiteSpace(targetPath) ? null : targetPath.Trim();

    private static string CaptureCurrentThreadTag()
    {
        var probe = Volatile.Read(ref _uiThreadAccessProbe);
        if (probe is not null)
        {
            try
            {
                if (probe())
                {
                    return "UI";
                }
            }
            catch
            {
                // 宿主调度上下文尚未就绪或已释放时回退为托管线程编号。
            }
        }

        return $"W#{Environment.CurrentManagedThreadId:0000}";
    }

    /// <summary>
    /// 从 JsonException 或包含如 <c>$.definition.infoBars[...]: ...</c> 的异常消息中提取精确报错路径。
    /// </summary>
    public static string? ExtractTargetPath(
        Exception? exception,
        string? fallbackText = null,
        IReadOnlyList<string>? details = null)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is JsonException { Path.Length: > 0 } json)
            {
                return json.Path;
            }

            if (TryScanDollarPath(current.Message) is { } messagePath)
            {
                return messagePath;
            }
        }

        if (TryScanDollarPath(fallbackText) is { } summaryPath)
        {
            return summaryPath;
        }

        if (details is not null)
        {
            foreach (var detail in details)
            {
                if (TryScanDollarPath(detail) is { } detailPath)
                {
                    return detailPath;
                }
            }
        }

        return null;
    }

    private static string? TryScanDollarPath(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var start = text.IndexOf("$.", StringComparison.Ordinal);
        if (start < 0)
        {
            return null;
        }

        var end = start + 2;
        while (end < text.Length)
        {
            var ch = text[end];
            if (char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' or '[' or ']' or '/')
            {
                end++;
                continue;
            }

            break;
        }

        // 去除路径末尾可能紧邻句号的标点
        while (end > start + 2 && text[end - 1] == '.')
        {
            end--;
        }

        return end > start + 2 ? text[start..end] : null;
    }
}
