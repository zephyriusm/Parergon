using System.Net;
using System.Text;
using Parergon.Updates;
using Xunit;

namespace Parergon.Updates.Tests;

public sealed class GitHubReleaseClientTests
{
    [Theory]
    [InlineData("win-x64", "Parergon-1.2.3-win-x64.zip", "Parergon-1.2.3-win-x64.zip.sha256",
        PlatformPackageFormat.PortableZip)]
    [InlineData("osx-arm64", "Parergon-1.2.3-osx-arm64.dmg", "Parergon-1.2.3-osx-arm64.dmg.sha256",
        PlatformPackageFormat.MacOsDmg)]
    [InlineData("osx-x64", "Parergon-1.2.3-osx-x64.dmg", "Parergon-1.2.3-osx-x64.dmg.sha256",
        PlatformPackageFormat.MacOsDmg)]
    [InlineData("linux-x64", "Parergon-1.2.3-linux-x64.deb", "Parergon-1.2.3-linux-x64.deb.sha256",
        PlatformPackageFormat.LinuxDeb)]
    [InlineData("linux-arm64", "Parergon-1.2.3-linux-arm64.deb", "Parergon-1.2.3-linux-arm64.deb.sha256",
        PlatformPackageFormat.LinuxDeb)]
    public void ResolveExpectedAssetNames_matches_all_five_release_platforms(
        string rid,
        string expectedPkg,
        string expectedChecksum,
        PlatformPackageFormat expectedFormat)
    {
        var result = GitHubReleaseClient.ResolveExpectedAssetNames(new AppVersion(1, 2, 3), rid);
        Assert.Equal(expectedPkg, result.PackageFileName);
        Assert.Equal(expectedChecksum, result.ChecksumFileName);
        Assert.Equal(expectedFormat, result.Format);
    }

    [Fact]
    public void ApplyMirrorPrefix_supports_plain_prefix_and_url_template_and_rejects_unsafe_schemes()
    {
        const string raw = "https://github.com/zephyriusm/Parergon/releases/download/v1.1.0/Parergon-1.1.0-win-x64.zip";

        Assert.Equal(raw, GitHubReleaseClient.ApplyMirrorPrefix(raw, null));
        Assert.Equal(raw, GitHubReleaseClient.ApplyMirrorPrefix(raw, "   "));
        Assert.Equal(
            "https://mirror.example/https://github.com/zephyriusm/Parergon/releases/download/v1.1.0/Parergon-1.1.0-win-x64.zip",
            GitHubReleaseClient.ApplyMirrorPrefix(raw, "https://mirror.example"));
        Assert.Equal(
            "https://mirror.example/fetch?target=" + Uri.EscapeDataString(raw),
            GitHubReleaseClient.ApplyMirrorPrefix(raw, "https://mirror.example/fetch?target={url}"));

        Assert.Throws<ArgumentException>(() => GitHubReleaseClient.ApplyMirrorPrefix(raw, "ftp://mirror.example/"));
        Assert.Throws<ArgumentException>(() => GitHubReleaseClient.ApplyMirrorPrefix(raw, "file:///C:/evil"));
    }

    [Fact]
    public async Task FetchLatestReleaseAsync_parses_release_and_applies_mirror_prefix()
    {
        var json = """
                   {
                     "tag_name": "v1.1.0",
                     "draft": false,
                     "prerelease": false,
                     "html_url": "https://github.com/zephyriusm/Parergon/releases/tag/v1.1.0",
                     "published_at": "2026-12-20T08:00:00Z",
                     "body": "## Highlights\n- Faster previews",
                     "assets": [
                       {
                         "name": "Parergon-1.1.0-win-x64.zip",
                         "browser_download_url": "https://github.com/zephyriusm/Parergon/releases/download/v1.1.0/Parergon-1.1.0-win-x64.zip",
                         "size": 1024
                       },
                       {
                         "name": "Parergon-1.1.0-win-x64.zip.sha256",
                         "browser_download_url": "https://github.com/zephyriusm/Parergon/releases/download/v1.1.0/Parergon-1.1.0-win-x64.zip.sha256",
                         "size": 96
                       }
                     ]
                   }
                   """;

        using var http   = new HttpClient(new StubHandler(_ => JsonResponse(json)));
        using var client = new GitHubReleaseClient(new AppVersion(1, 0, 0), http);

        var info = await client.FetchLatestReleaseAsync(
            "zephyriusm",
            "Parergon",
            "win-x64",
            mirrorPrefix: "https://gh.proxy.invalid/",
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotNull(info);
        Assert.Equal(new AppVersion(1, 1, 0), info.Version);
        Assert.Equal("v1.1.0", info.TagName);
        Assert.Equal(PlatformPackageFormat.PortableZip, info.PackageFormat);
        Assert.StartsWith("https://gh.proxy.invalid/https://github.com/", info.PackageAsset.DownloadUrl);
        Assert.StartsWith("https://gh.proxy.invalid/https://github.com/", info.ChecksumAsset.DownloadUrl);
    }

    [Theory]
    [InlineData("""{"tag_name":"v1.1.0","draft":true,"prerelease":false,"assets":[]}""")]
    [InlineData("""{"tag_name":"v1.1.0-beta.1","draft":false,"prerelease":true,"assets":[]}""")]
    [InlineData("""{"tag_name":"not-a-version","draft":false,"prerelease":false,"assets":[]}""")]
    public async Task FetchLatestReleaseAsync_returns_null_for_draft_prerelease_or_invalid_tag(string json)
    {
        using var http   = new HttpClient(new StubHandler(_ => JsonResponse(json)));
        using var client = new GitHubReleaseClient(new AppVersion(1, 0, 0), http);

        var info = await client.FetchLatestReleaseAsync("zephyriusm", "Parergon", "win-x64",
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.Null(info);
    }

    [Fact]
    public async Task FetchLatestReleaseAsync_returns_null_on_404_and_throws_when_checksum_asset_missing()
    {
        using var notFoundHttp = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        using var notFoundClient = new GitHubReleaseClient(new AppVersion(1, 0, 0), notFoundHttp);
        Assert.Null(await notFoundClient.FetchLatestReleaseAsync("zephyriusm", "Parergon", "win-x64",
            cancellationToken: TestContext.Current.CancellationToken));

        var missingShaJson = """
                             {
                               "tag_name": "v1.1.0",
                               "draft": false,
                               "prerelease": false,
                               "assets": [
                                 {
                                   "name": "Parergon-1.1.0-win-x64.zip",
                                   "browser_download_url": "https://example.invalid/Parergon-1.1.0-win-x64.zip",
                                   "size": 1024
                                 }
                               ]
                             }
                             """;

        using var incompleteHttp   = new HttpClient(new StubHandler(_ => JsonResponse(missingShaJson)));
        using var incompleteClient = new GitHubReleaseClient(new AppVersion(1, 0, 0), incompleteHttp);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            incompleteClient.FetchLatestReleaseAsync("zephyriusm", "Parergon", "win-x64",
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.Contains(".sha256", error.Message);
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json"), };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
