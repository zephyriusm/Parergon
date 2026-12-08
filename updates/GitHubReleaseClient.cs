using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Parergon.Updates;

/// <summary>
/// 轻量 GitHub Releases API 客户端：零遥测查询最新正式版本并匹配当前平台资产与镜像前缀。
/// </summary>
public sealed class GitHubReleaseClient : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly bool       _ownsHttpClient;
    private readonly AppVersion _currentVersion;

    public GitHubReleaseClient(AppVersion currentVersion, HttpClient? httpClient = null)
    {
        _currentVersion = currentVersion;
        if (httpClient is not null)
        {
            _httpClient     = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _httpClient     = new HttpClient();
            _ownsHttpClient = true;
        }
    }

    public static string? DetectCurrentRuntimeIdentifier()
    {
        var arch = RuntimeInformation.OSArchitecture;
        if (OperatingSystem.IsWindows())
        {
            return arch == Architecture.X64 ? "win-x64" : null;
        }

        if (OperatingSystem.IsMacOS())
        {
            return arch switch
            {
                Architecture.Arm64 => "osx-arm64",
                Architecture.X64 => "osx-x64",
                _ => null,
            };
        }

        if (OperatingSystem.IsLinux())
        {
            return arch switch
            {
                Architecture.X64 => "linux-x64",
                Architecture.Arm64 => "linux-arm64",
                _ => null,
            };
        }

        return null;
    }

    public static (string PackageFileName, string ChecksumFileName, PlatformPackageFormat Format)
        ResolveExpectedAssetNames(AppVersion version, string runtimeIdentifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeIdentifier);

        var (packageName, format) = runtimeIdentifier switch
        {
            "win-x64" => ($"Parergon-{version}-win-x64.zip", PlatformPackageFormat.PortableZip),
            "osx-arm64" or "osx-x64" => ($"Parergon-{version}-{runtimeIdentifier}.dmg", PlatformPackageFormat.MacOsDmg),
            "linux-x64" or "linux-arm64" => ($"Parergon-{version}-{runtimeIdentifier}.deb",
                PlatformPackageFormat.LinuxDeb),
            _ => throw new NotSupportedException($"Unsupported runtime identifier '{runtimeIdentifier}'."),
        };

        return (packageName, packageName + ".sha256", format);
    }

    public static string ApplyMirrorPrefix(string originalUrl, string? mirrorPrefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(originalUrl);
        if (string.IsNullOrWhiteSpace(mirrorPrefix))
        {
            return originalUrl;
        }

        var trimmed = mirrorPrefix.Trim();
        var probe   = trimmed.Replace("{url}", "https://example.invalid/asset", StringComparison.Ordinal);
        if (!Uri.TryCreate(probe, UriKind.Absolute, out var parsed)
            || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Mirror prefix must be an absolute HTTP or HTTPS URL.", nameof(mirrorPrefix));
        }

        if (trimmed.Contains("{url}", StringComparison.Ordinal))
        {
            return trimmed.Replace("{url}", Uri.EscapeDataString(originalUrl), StringComparison.Ordinal);
        }

        return trimmed.EndsWith('/') ? trimmed + originalUrl : trimmed + "/" + originalUrl;
    }

    public async Task<UpdateReleaseInfo?> FetchLatestReleaseAsync(
        string owner,
        string repo,
        string runtimeIdentifier,
        string? mirrorPrefix = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(repo);
        ArgumentException.ThrowIfNullOrWhiteSpace(runtimeIdentifier);

        var apiUrl =
            $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases/latest";
        using var request = new HttpRequestMessage(HttpMethod.Get, apiUrl);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.UserAgent.ParseAdd($"Parergon-Updater/{_currentVersion}");

        using var response = await _httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        var root = document.RootElement;
        if (TryGetBoolean(root, "draft") || TryGetBoolean(root, "prerelease"))
        {
            return null;
        }

        var tagName = TryGetString(root, "tag_name");
        if (!AppVersion.TryParse(tagName, out var version))
        {
            return null;
        }

        var (expectedPackage, expectedChecksum, format) = ResolveExpectedAssetNames(version, runtimeIdentifier);
        var assets = ParseAssets(root);

        if (!assets.TryGetValue(expectedPackage, out var packageAsset))
        {
            throw new InvalidOperationException(
                $"Release '{tagName}' does not contain the expected package '{expectedPackage}'.");
        }

        if (!assets.TryGetValue(expectedChecksum, out var checksumAsset))
        {
            throw new InvalidOperationException(
                $"Release '{tagName}' does not contain the expected checksum '{expectedChecksum}'.");
        }

        var releaseUrl = TryGetString(root, "html_url") ?? $"https://github.com/{owner}/{repo}/releases/tag/{tagName}";
        var releaseNotes = TryGetString(root, "body") ?? string.Empty;
        DateTimeOffset? publishedAt = null;
        if (TryGetString(root, "published_at") is { } publishedRaw
            && DateTimeOffset.TryParse(publishedRaw, out var parsedDate))
        {
            publishedAt = parsedDate;
        }

        return new UpdateReleaseInfo(
            Version: version,
            TagName: tagName!,
            ReleasePageUrl: releaseUrl,
            ReleaseNotes: releaseNotes,
            PublishedAt: publishedAt,
            PackageAsset: packageAsset with { DownloadUrl = ApplyMirrorPrefix(packageAsset.DownloadUrl, mirrorPrefix) },
            ChecksumAsset: checksumAsset with
            {
                DownloadUrl = ApplyMirrorPrefix(checksumAsset.DownloadUrl, mirrorPrefix)
            },
            PackageFormat: format,
            RuntimeIdentifier: runtimeIdentifier);
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private static Dictionary<string, ReleaseAsset> ParseAssets(JsonElement root)
    {
        var assets = new Dictionary<string, ReleaseAsset>(StringComparer.Ordinal);
        if (!root.TryGetProperty("assets", out var assetsElement) || assetsElement.ValueKind != JsonValueKind.Array)
        {
            return assets;
        }

        foreach (var item in assetsElement.EnumerateArray())
        {
            var name = TryGetString(item, "name");
            var url  = TryGetString(item, "browser_download_url");
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
            {
                continue;
            }

            long size = 0;
            if (item.TryGetProperty("size", out var sizeElement) && sizeElement.ValueKind == JsonValueKind.Number)
            {
                sizeElement.TryGetInt64(out size);
            }

            assets[name] = new ReleaseAsset(name, url, Math.Max(0, size));
        }

        return assets;
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        return null;
    }

    private static bool TryGetBoolean(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var prop)
               && prop.ValueKind is JsonValueKind.True or JsonValueKind.False
               && prop.GetBoolean();
    }
}
