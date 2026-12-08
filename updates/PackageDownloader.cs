using System.IO.Compression;
using System.Security.Cryptography;

namespace Parergon.Updates;

/// <summary>
/// 安装包流式下载器、SHA-256 校验器与安全 ZIP 暂存解压器（防路径穿越）。
/// </summary>
public sealed class PackageDownloader : IDisposable
{
    private const           int        BufferSize           = 64 * 1024;
    private static readonly TimeSpan   ProgressReportPeriod = TimeSpan.FromMilliseconds(100);
    private static readonly char[]     WhitespaceSeparators = [' ', '\t', '\r', '\n'];
    private readonly        HttpClient _httpClient;
    private readonly        bool       _ownsHttpClient;
    private readonly        AppVersion _currentVersion;

    public PackageDownloader(AppVersion currentVersion, HttpClient? httpClient = null)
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

    public static string ParseSha256ChecksumFile(string content, string expectedFileName)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new InvalidDataException("The checksum file is empty.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(expectedFileName);

        var lines = content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length != 1)
        {
            throw new InvalidDataException("The checksum file must contain exactly one entry.");
        }

        var tokens = lines[0].Split(WhitespaceSeparators, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length != 2)
        {
            throw new InvalidDataException("The checksum line must follow '<sha256>  <filename>'.");
        }

        var hash     = tokens[0].Trim();
        var fileName = tokens[1].Trim();
        if (hash.Length != 64 || !IsAsciiHex(hash))
        {
            throw new InvalidDataException("The checksum digest is not a valid 64-character SHA-256 hex string.");
        }

        if (fileName.Contains('/') || fileName.Contains('\\')
                                   || !string.Equals(fileName, expectedFileName, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Checksum filename '{fileName}' does not match expected package '{expectedFileName}'.");
        }

        return hash.ToLowerInvariant();
    }

    public async Task<string> DownloadAndVerifyAsync(
        UpdateReleaseInfo release,
        string updatesDirectory,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default,
        Action? onVerifying = null)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentException.ThrowIfNullOrWhiteSpace(updatesDirectory);

        var fullUpdatesDir = Path.GetFullPath(updatesDirectory);
        Directory.CreateDirectory(fullUpdatesDir);

        var checksumText = await FetchStringAsync(release.ChecksumAsset.DownloadUrl, cancellationToken)
            .ConfigureAwait(false);
        var expectedSha256 = ParseSha256ChecksumFile(checksumText, release.PackageAsset.Name);

        var finalPath = Path.Combine(fullUpdatesDir, release.PackageAsset.Name);
        if (File.Exists(finalPath))
        {
            onVerifying?.Invoke();
            var existingHash = await ComputeFileSha256Async(finalPath, cancellationToken).ConfigureAwait(false);
            if (string.Equals(existingHash, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                var size = new FileInfo(finalPath).Length;
                progress?.Report(new UpdateDownloadProgress(size, size));
                CleanupObsoletePackages(fullUpdatesDir, release.PackageAsset.Name);
                return finalPath;
            }
        }

        var partPath = Path.Combine(fullUpdatesDir, release.PackageAsset.Name + ".part");
        TryDeleteFile(partPath);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, release.PackageAsset.DownloadUrl);
            request.Headers.UserAgent.ParseAdd($"Parergon-Updater/{_currentVersion}");

            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength
                             ?? (release.PackageAsset.SizeBytes > 0 ? release.PackageAsset.SizeBytes : null);

            await using var networkStream =
                await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

            long bytesReceived = 0;
            var  lastReportAt  = DateTimeOffset.MinValue;
            var  buffer        = new byte[BufferSize];

            await using (var fileStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None,
                             BufferSize, useAsync: true))
            {
                while (true)
                {
                    var read = await networkStream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                        .ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    hasher.AppendData(buffer, 0, read);
                    bytesReceived += read;

                    var now = DateTimeOffset.UtcNow;
                    if (now - lastReportAt >= ProgressReportPeriod)
                    {
                        lastReportAt = now;
                        progress?.Report(new UpdateDownloadProgress(bytesReceived, totalBytes));
                    }
                }

                await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            progress?.Report(new UpdateDownloadProgress(bytesReceived, totalBytes ?? bytesReceived));
            onVerifying?.Invoke();

            var actualSha256 = Convert.ToHexStringLower(hasher.GetHashAndReset());
            if (!string.Equals(actualSha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"SHA-256 verification failed for '{release.PackageAsset.Name}'. Expected {expectedSha256}, actual {actualSha256}.");
            }

            File.Move(partPath, finalPath, overwrite: true);
            CleanupObsoletePackages(fullUpdatesDir, release.PackageAsset.Name);
            return finalPath;
        }
        catch
        {
            TryDeleteFile(partPath);
            throw;
        }
    }

    public static string ExtractPortableZipToStaging(string zipPath, string stagingDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(stagingDirectory);

        var fullZipPath     = Path.GetFullPath(zipPath);
        var fullStagingRoot = Path.GetFullPath(stagingDirectory);

        if (Directory.Exists(fullStagingRoot))
        {
            Directory.Delete(fullStagingRoot, recursive: true);
        }

        Directory.CreateDirectory(fullStagingRoot);

        var rootWithSeparator = fullStagingRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullStagingRoot
            : fullStagingRoot + Path.DirectorySeparatorChar;
        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        using var archive = ZipFile.OpenRead(fullZipPath);
        foreach (var entry in archive.Entries)
        {
            var normalizedEntry = entry.FullName.Replace('\\', '/');
            if (normalizedEntry.StartsWith('/')
                || normalizedEntry.Contains(':', StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Zip entry '{entry.FullName}' uses an unsafe absolute path.");
            }

            var destinationPath = Path.GetFullPath(Path.Combine(fullStagingRoot, normalizedEntry));
            if (!destinationPath.StartsWith(rootWithSeparator, pathComparison)
                && !string.Equals(destinationPath, fullStagingRoot, pathComparison))
            {
                throw new InvalidDataException($"Zip entry '{entry.FullName}' escapes the staging directory.");
            }

            if (string.IsNullOrEmpty(entry.Name) && normalizedEntry.EndsWith('/'))
            {
                Directory.CreateDirectory(destinationPath);
                continue;
            }

            var parentDir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            entry.ExtractToFile(destinationPath, overwrite: true);
        }

        var topFiles = Directory.GetFiles(fullStagingRoot);
        var topDirs  = Directory.GetDirectories(fullStagingRoot);
        if (topFiles.Length == 0 && topDirs.Length == 1)
        {
            return topDirs[0];
        }

        return fullStagingRoot;
    }

    public static void CleanupObsoletePackages(string updatesDirectory, string activePackageFileName)
    {
        if (!Directory.Exists(updatesDirectory))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(updatesDirectory))
        {
            var name = Path.GetFileName(file);
            if (string.Equals(name, activePackageFileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".deb", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(file);
            }
        }
    }

    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private async Task<string> FetchStringAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd($"Parergon-Updater/{_currentVersion}");
        using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ComputeFileSha256Async(string filePath, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize,
            useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    private static bool IsAsciiHex(string text)
    {
        foreach (var ch in text)
        {
            var valid = ch is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');
            if (!valid)
            {
                return false;
            }
        }

        return true;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
