using System.Globalization;

namespace Parergon.Updates;

/// <summary>支持更新的组件类型枚举，预留后续多组件增量与热更新扩展。</summary>
public enum UpdateComponent
{
    App,
    Logos,
    Templates,
    ExifTool,
}

/// <summary>更新器运行状态枚举。</summary>
public enum UpdateStatus
{
    Idle,
    Checking,
    UpToDate,
    UpdateAvailable,
    Downloading,
    Verifying,
    ReadyToInstall,
    Failed,
}

/// <summary>各平台对应的发布包格式。</summary>
public enum PlatformPackageFormat
{
    PortableZip,
    MacOsDmg,
    LinuxDeb,
}

/// <summary>严格的三段式语义化版本号（MAJOR.MINOR.PATCH）。</summary>
public readonly record struct AppVersion(int Major, int Minor, int Patch) : IComparable<AppVersion>
{
    public static bool TryParse(string? raw, out AppVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var text = raw.Trim();
        if (text[0] is 'v' or 'V')
        {
            text = text[1..];
        }

        var plusIndex = text.IndexOf('+');
        if (plusIndex >= 0)
        {
            text = text[..plusIndex];
        }

        // 阶段 2B 仅匹配正式稳定版三段数字标签，拒绝预发布后缀（如 -beta.1）。
        if (text.Contains('-'))
        {
            return false;
        }

        var parts = text.Split('.');
        if (parts.Length != 3)
        {
            return false;
        }

        if (!TryParseSegment(parts[0], out var major)
            || !TryParseSegment(parts[1], out var minor)
            || !TryParseSegment(parts[2], out var patch))
        {
            return false;
        }

        version = new AppVersion(major, minor, patch);
        return true;
    }

    public int CompareTo(AppVersion other)
    {
        var majorDiff = Major.CompareTo(other.Major);
        if (majorDiff != 0)
        {
            return majorDiff;
        }

        var minorDiff = Minor.CompareTo(other.Minor);
        return minorDiff != 0 ? minorDiff : Patch.CompareTo(other.Patch);
    }

    public static bool operator <(AppVersion left, AppVersion right) => left.CompareTo(right) < 0;

    public static bool operator <=(AppVersion left, AppVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >(AppVersion left, AppVersion right) => left.CompareTo(right) > 0;

    public static bool operator >=(AppVersion left, AppVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";

    private static bool TryParseSegment(string segment, out int value)
    {
        value = 0;
        if (segment.Length == 0 || (segment.Length > 1 && segment[0] == '0'))
        {
            return false;
        }

        foreach (var ch in segment)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }
        }

        return int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0;
    }
}

/// <summary>GitHub Release 中的单个附件元数据。</summary>
public sealed record ReleaseAsset(string Name, string DownloadUrl, long SizeBytes);

/// <summary>面向当前运行平台的已解析发行版信息。</summary>
public sealed record UpdateReleaseInfo(
    AppVersion Version,
    string TagName,
    string ReleasePageUrl,
    string ReleaseNotes,
    DateTimeOffset? PublishedAt,
    ReleaseAsset PackageAsset,
    ReleaseAsset ChecksumAsset,
    PlatformPackageFormat PackageFormat,
    string RuntimeIdentifier,
    UpdateComponent Component = UpdateComponent.App);

/// <summary>安装包下载进度快照。</summary>
public sealed record UpdateDownloadProgress(long BytesReceived, long? TotalBytes)
{
    public double? Percentage =>
        TotalBytes is > 0
            ? Math.Clamp((double)BytesReceived * 100.0 / TotalBytes.Value, 0.0, 100.0)
            : null;
}

/// <summary>更新协调器的不可变状态快照。</summary>
public sealed record UpdateStateSnapshot(
    UpdateStatus Status,
    AppVersion CurrentVersion,
    UpdateReleaseInfo? AvailableRelease,
    UpdateDownloadProgress? Progress,
    string? DownloadedPackagePath,
    string? ErrorMessage,
    DateTimeOffset? LastCheckedAt);

/// <summary>更新模块的运行参数配置。</summary>
public sealed record UpdateOptions
{
    public string RepositoryOwner
    {
        get;
        init;
    } = "zephyriusm";

    public string RepositoryName
    {
        get;
        init;
    } = "Parergon";

    public string? MirrorPrefix
    {
        get;
        init;
    }

    public required string UpdatesDirectory
    {
        get;
        init;
    }

    public required string ApplicationDirectory
    {
        get;
        init;
    }

    public string? ExecutablePath
    {
        get;
        init;
    }

    public string? RuntimeIdentifierOverride
    {
        get;
        init;
    }

    public TimeSpan RequestTimeout
    {
        get;
        init;
    } = TimeSpan.FromSeconds(30);

    public Action<string>? Log
    {
        get;
        init;
    }
}
