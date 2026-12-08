namespace Parergon.App.Services;

/// <summary>安全相对路径解析的失败原因分类。</summary>
internal enum SafeRelativePathFailure
{
    None,
    Empty,
    Rooted,
    InvalidSegment,
    InvalidPath,
    EscapesRoot,
    ReparsePoint,
}

/// <summary>控制相对路径安全解析的严格程度。</summary>
internal sealed record SafeRelativePathOptions
{
    public static SafeRelativePathOptions Standard
    {
        get;
    } = new();

    public static SafeRelativePathOptions StrictContained
    {
        get;
    } = new()
    {
        TrimInput = false, RejectColon = true, RejectEmptyOrDotSegments = true, RejectReparsePointAncestors = true,
    };

    public bool TrimInput
    {
        get;
        init;
    } = true;

    public bool RejectColon
    {
        get;
        init;
    }

    public bool RejectEmptyOrDotSegments
    {
        get;
        init;
    }

    public bool RejectReparsePointAncestors
    {
        get;
        init;
    }
}

/// <summary>
/// 统一解析并约束资源清单元信息中的相对路径，防止绝对路径、父目录穿越、同前缀越界或符号链接逃逸。
/// </summary>
internal static class SafeRelativePathResolver
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static bool TryResolve(
        string rootDirectory,
        string? relativePath,
        out string absolutePath,
        out SafeRelativePathFailure failure,
        out string? errorDetail,
        SafeRelativePathOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        absolutePath = string.Empty;
        failure      = SafeRelativePathFailure.None;
        errorDetail  = null;

        var resolvedOptions = options ?? SafeRelativePathOptions.Standard;
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            failure = SafeRelativePathFailure.Empty;
            return false;
        }

        var candidate = resolvedOptions.TrimInput ? relativePath.Trim() : relativePath;
        if (candidate.Length == 0)
        {
            failure = SafeRelativePathFailure.Empty;
            return false;
        }

        if (Path.IsPathRooted(candidate))
        {
            failure = SafeRelativePathFailure.Rooted;
            return false;
        }

        if (resolvedOptions.RejectColon && candidate.Contains(':'))
        {
            failure = SafeRelativePathFailure.InvalidSegment;
            return false;
        }

        if (resolvedOptions.RejectEmptyOrDotSegments
            && candidate.Split('/', '\\').Any(static part => part is "" or "." or ".."))
        {
            failure = SafeRelativePathFailure.InvalidSegment;
            return false;
        }

        var    fullRoot   = Path.GetFullPath(rootDirectory);
        var    rootPrefix = Path.TrimEndingDirectorySeparator(fullRoot) + Path.DirectorySeparatorChar;
        string resolved;
        try
        {
            resolved = Path.GetFullPath(Path.Combine(fullRoot, candidate));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                                              or PathTooLongException)
        {
            failure     = SafeRelativePathFailure.InvalidPath;
            errorDetail = exception.Message;
            return false;
        }

        if (!resolved.StartsWith(rootPrefix, PathComparison))
        {
            failure = SafeRelativePathFailure.EscapesRoot;
            return false;
        }

        if (resolvedOptions.RejectReparsePointAncestors
            && HasReparsePointAncestor(fullRoot, resolved))
        {
            failure = SafeRelativePathFailure.ReparsePoint;
            return false;
        }

        absolutePath = resolved;
        return true;
    }

    public static bool TryValidateRelativeSubdirectory(
        string? rawSubdirectory,
        out string? normalizedSubdirectory,
        out SafeRelativePathFailure failure)
    {
        normalizedSubdirectory = null;
        failure                = SafeRelativePathFailure.None;
        if (string.IsNullOrWhiteSpace(rawSubdirectory))
        {
            return true;
        }

        var trimmed = rawSubdirectory.Trim();
        if (Path.IsPathRooted(trimmed))
        {
            failure = SafeRelativePathFailure.Rooted;
            return false;
        }

        var segments = trimmed.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(static seg => seg == ".."))
        {
            failure = SafeRelativePathFailure.EscapesRoot;
            return false;
        }

        normalizedSubdirectory = trimmed;
        return true;
    }

    private static bool HasReparsePointAncestor(string normalizedRoot, string resolvedFile)
    {
        var rootWithoutSeparator = Path.TrimEndingDirectorySeparator(normalizedRoot);
        for (DirectoryInfo? parent = new(Path.GetDirectoryName(resolvedFile)!);
             parent is not null;
             parent = parent.Parent)
        {
            if (string.Equals(Path.TrimEndingDirectorySeparator(parent.FullName), rootWithoutSeparator, PathComparison))
            {
                break;
            }

            if (parent.Exists && (parent.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }
        }

        return false;
    }
}
