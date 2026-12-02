using System.Text;

namespace Parergon.App.Models.Diagnostics;

/// <summary>
/// 提取面向排障与剪贴板复制的精简异常链与调用栈，过滤框架异步调度样板帧。
/// </summary>
public static class DiagnosticStackFormatter
{
    private const int MaxFramesPerException = 8;
    private const int MaxInnerDepth         = 4;

    private static readonly string[] IgnoredFramePrefixes =
    [
        "System.Runtime.CompilerServices.",
        "System.Runtime.ExceptionServices.",
        "System.Threading.ExecutionContext.",
        "System.Threading.Tasks.Task.",
        "Avalonia.Threading.Dispatcher.",
        "CommunityToolkit.Mvvm.Input.",
    ];

    /// <summary>
    /// 格式化异常类型、原始消息及精简调用栈（含内部异常链）。
    /// </summary>
    public static string FormatExceptionChain(Exception exception, bool includeStackTrace = true)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var builder = new StringBuilder();
        AppendExceptionCore(builder, exception, depth: 0, includeStackTrace);
        return builder.ToString().TrimEnd();
    }

    /// <summary>
    /// 仅提取顶层及内部异常的精简堆栈帧文本。
    /// </summary>
    public static string? FormatCompactStackTrace(Exception? exception)
    {
        if (exception is null)
        {
            return null;
        }

        var builder = new StringBuilder();
        AppendStackFrames(builder, exception.StackTrace);

        var current = exception.InnerException;
        var depth   = 1;
        while (current is not null && depth <= MaxInnerDepth)
        {
            if (!string.IsNullOrWhiteSpace(current.StackTrace))
            {
                if (builder.Length > 0)
                {
                    builder.AppendLine();
                }

                builder.Append("  --- Inner: ")
                    .Append(current.GetType().FullName ?? current.GetType().Name)
                    .Append(": ")
                    .AppendLine(CollapseWhitespace(current.Message));
                AppendStackFrames(builder, current.StackTrace);
            }

            current = current.InnerException;
            depth++;
        }

        var result = builder.ToString().TrimEnd();
        return result.Length == 0 ? null : result;
    }

    private static void AppendExceptionCore(
        StringBuilder builder,
        Exception exception,
        int depth,
        bool includeStackTrace)
    {
        if (depth > 0)
        {
            builder.Append("---> ");
        }

        builder.Append(exception.GetType().FullName ?? exception.GetType().Name)
            .Append(": ")
            .AppendLine(exception.Message.Trim());

        if (includeStackTrace)
        {
            AppendStackFrames(builder, exception.StackTrace);
        }

        if (depth >= MaxInnerDepth)
        {
            return;
        }

        if (exception is AggregateException aggregate && aggregate.InnerExceptions.Count > 1)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                AppendExceptionCore(builder, inner, depth + 1, includeStackTrace);
            }
        }
        else if (exception.InnerException is { } inner)
        {
            AppendExceptionCore(builder, inner, depth + 1, includeStackTrace);
        }
    }

    private static void AppendStackFrames(StringBuilder builder, string? rawStackTrace)
    {
        if (string.IsNullOrWhiteSpace(rawStackTrace))
        {
            return;
        }

        var lines    = rawStackTrace.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        var kept     = new List<string>(MaxFramesPerException);
        var filtered = 0;

        foreach (var rawLine in lines)
        {
            var trimmed = NormalizeFrameLine(rawLine);
            if (trimmed.Length == 0 || IsFrameworkBoilerplateFrame(trimmed))
            {
                continue;
            }

            if (kept.Count < MaxFramesPerException)
            {
                kept.Add(NormalizeSourcePath(trimmed));
            }
            else
            {
                filtered++;
            }
        }

        // 若异常完全发生在框架层导致业务帧为空，至少保留栈顶第一帧便于定位。
        if (kept.Count == 0 && lines.Length > 0)
        {
            var first = NormalizeFrameLine(lines[0]);
            if (first.Length > 0)
            {
                kept.Add(NormalizeSourcePath(first));
            }
        }

        foreach (var frame in kept)
        {
            builder.Append("  at ").AppendLine(frame);
        }

        if (filtered > 0)
        {
            builder.Append("  ... (+").Append(filtered).AppendLine(" frames)");
        }
    }

    private static string NormalizeFrameLine(string line)
    {
        var span = line.AsSpan().Trim();
        if (span.StartsWith("--- ", StringComparison.Ordinal))
        {
            return string.Empty;
        }

        if (span.StartsWith("at ", StringComparison.Ordinal))
        {
            span = span[3..].TrimStart();
        }
        else if (span.StartsWith("在 ", StringComparison.Ordinal))
        {
            span = span[2..].TrimStart();
        }

        return span.ToString();
    }

    private static bool IsFrameworkBoilerplateFrame(string frame)
    {
        foreach (var prefix in IgnoredFramePrefixes)
        {
            if (frame.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeSourcePath(string frame)
    {
        // 将绝对开发机路径收敛为仓库内相对路径（如 app/... 或 tests/...），兼顾可读性与隐私。
        foreach (var marker in new[] { @"\app\", "/app/", @"\tests\", "/tests/", @"\native\", "/native/" })
        {
            var markerIndex = frame.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (markerIndex <= 0)
            {
                continue;
            }

            var pathStart = frame.LastIndexOf(" in ", markerIndex, StringComparison.Ordinal);
            if (pathStart < 0)
            {
                pathStart = frame.LastIndexOf(" 位置 ", markerIndex, StringComparison.Ordinal);
            }

            if (pathStart >= 0)
            {
                var separatorEnd = frame.IndexOf(' ', pathStart + 1);
                if (separatorEnd > pathStart && separatorEnd <= markerIndex)
                {
                    var relative = frame[(markerIndex + 1)..].Replace('\\', '/');
                    return string.Concat(frame.AsSpan(0, separatorEnd + 1), relative);
                }
            }
        }

        return frame;
    }

    private static string CollapseWhitespace(string value) =>
        string.Join(' ', value.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}
