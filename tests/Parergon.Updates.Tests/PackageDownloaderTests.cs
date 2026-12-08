using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Parergon.Updates;
using Xunit;

namespace Parergon.Updates.Tests;

public sealed class PackageDownloaderTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "ParergonUpdatesPkgTests-" + Guid.NewGuid().ToString("N"));

    public PackageDownloaderTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void ParseSha256ChecksumFile_validates_hash_and_filename_strictly()
    {
        var digest = new string('a', 64);
        Assert.Equal(digest,
            PackageDownloader.ParseSha256ChecksumFile($"{digest.ToUpperInvariant()}  Parergon-1.1.0-win-x64.zip\n",
                "Parergon-1.1.0-win-x64.zip"));

        Assert.Throws<InvalidDataException>(() =>
            PackageDownloader.ParseSha256ChecksumFile("", "Parergon-1.1.0-win-x64.zip"));
        Assert.Throws<InvalidDataException>(() =>
            PackageDownloader.ParseSha256ChecksumFile("short  Parergon-1.1.0-win-x64.zip",
                "Parergon-1.1.0-win-x64.zip"));
        Assert.Throws<InvalidDataException>(() =>
            PackageDownloader.ParseSha256ChecksumFile($"{digest}  ../other.zip", "Parergon-1.1.0-win-x64.zip"));
        Assert.Throws<InvalidDataException>(() =>
            PackageDownloader.ParseSha256ChecksumFile($"{digest}  wrong-name.zip", "Parergon-1.1.0-win-x64.zip"));
    }

    [Fact]
    public async Task DownloadAndVerifyAsync_downloads_verifies_cleans_obsolete_and_reuses_cached_file()
    {
        var payload  = Encoding.UTF8.GetBytes("parergon-zip-payload-" + new string('x', 8192));
        var sha256   = Convert.ToHexStringLower(SHA256.HashData(payload));
        var fileName = "Parergon-1.1.0-win-x64.zip";
        var release  = CreateRelease(fileName, payload.Length);

        var obsoleteFile = Path.Combine(_root, "Parergon-1.0.0-win-x64.zip");
        await File.WriteAllBytesAsync(obsoleteFile, [1, 2, 3], TestContext.Current.CancellationToken);

        var packageDownloadCalls = 0;
        using var http = new HttpClient(new StubHandler(request =>
        {
            if (request.RequestUri!.AbsoluteUri.EndsWith(".sha256", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"{sha256}  {fileName}\n", Encoding.UTF8, "text/plain"),
                };
            }

            packageDownloadCalls++;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload), };
        }));

        using var downloader = new PackageDownloader(new AppVersion(1, 0, 0), http);
        var       reports    = new List<UpdateDownloadProgress>();
        var       progress   = new ImmediateProgress(reports.Add);

        var path = await downloader.DownloadAndVerifyAsync(release, _root, progress,
            TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(_root, fileName), path);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(path + ".part"));
        Assert.False(File.Exists(obsoleteFile));
        Assert.Equal(1, packageDownloadCalls);
        Assert.Contains(reports, item => item.Percentage is >= 99.9);

        // 二次请求相同已校验缓存包时不应再发起安装包二进制下载。
        var secondPath = await downloader.DownloadAndVerifyAsync(release, _root,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(path, secondPath);
        Assert.Equal(1, packageDownloadCalls);
    }

    [Fact]
    public async Task DownloadAndVerifyAsync_rejects_tampered_payload_and_removes_part_file()
    {
        var payload  = Encoding.UTF8.GetBytes("tampered-bytes");
        var wrongSha = new string('0', 64);
        var fileName = "Parergon-1.1.0-win-x64.zip";
        var release  = CreateRelease(fileName, payload.Length);

        using var http = new HttpClient(new StubHandler(request =>
        {
            if (request.RequestUri!.AbsoluteUri.EndsWith(".sha256", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"{wrongSha}  {fileName}\n", Encoding.UTF8, "text/plain"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload), };
        }));

        using var downloader = new PackageDownloader(new AppVersion(1, 0, 0), http);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            downloader.DownloadAndVerifyAsync(release, _root,
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.False(File.Exists(Path.Combine(_root, fileName)));
        Assert.False(File.Exists(Path.Combine(_root, fileName + ".part")));
    }

    [Fact]
    public void ExtractPortableZipToStaging_unwraps_single_top_folder_and_blocks_zip_slip()
    {
        var validZip = Path.Combine(_root, "valid.zip");
        using (var archive = ZipFile.Open(validZip, ZipArchiveMode.Create))
        {
            WriteZipEntry(archive, "Parergon/Parergon.exe", "exe-bytes");
            WriteZipEntry(archive, "Parergon/config/defaults.json", "{}");
        }

        var stagingRoot = Path.Combine(_root, "staging-valid");
        var payloadDir  = PackageDownloader.ExtractPortableZipToStaging(validZip, stagingRoot);

        Assert.Equal(Path.Combine(stagingRoot, "Parergon"), payloadDir);
        Assert.Equal("exe-bytes", File.ReadAllText(Path.Combine(payloadDir, "Parergon.exe")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(payloadDir, "config", "defaults.json")));

        var slipZip = Path.Combine(_root, "slip.zip");
        using (var archive = ZipFile.Open(slipZip, ZipArchiveMode.Create))
        {
            WriteZipEntry(archive, "../escaped.txt", "evil");
        }

        var slipStaging = Path.Combine(_root, "staging-slip");
        Assert.Throws<InvalidDataException>(() => PackageDownloader.ExtractPortableZipToStaging(slipZip, slipStaging));
        Assert.False(File.Exists(Path.Combine(_root, "escaped.txt")));
    }

    private static UpdateReleaseInfo CreateRelease(string fileName, long size) => new(
        Version: new AppVersion(1, 1, 0),
        TagName: "v1.1.0",
        ReleasePageUrl: "https://example.invalid/release",
        ReleaseNotes: "Notes",
        PublishedAt: null,
        PackageAsset: new ReleaseAsset(fileName, $"https://example.invalid/{fileName}", size),
        ChecksumAsset: new ReleaseAsset(fileName + ".sha256", $"https://example.invalid/{fileName}.sha256", 96),
        PackageFormat: PlatformPackageFormat.PortableZip,
        RuntimeIdentifier: "win-x64");

    private static void WriteZipEntry(ZipArchive archive, string entryName, string content)
    {
        var       entry  = archive.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    private sealed class ImmediateProgress(Action<UpdateDownloadProgress> callback) : IProgress<UpdateDownloadProgress>
    {
        public void Report(UpdateDownloadProgress value) => callback(value);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
