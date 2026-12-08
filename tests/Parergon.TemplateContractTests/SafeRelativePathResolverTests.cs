using Parergon.App.Models.Fonts;
using Parergon.App.Models.Logos;
using Parergon.App.Services;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class SafeRelativePathResolverTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "Parergon.SafePathTests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void TryResolve_accepts_relative_and_nested_paths_under_root()
    {
        var baseDir = Path.Combine(_root, "assets");
        Assert.True(SafeRelativePathResolver.TryResolve(
            baseDir,
            " sub/brand.svg ",
            out var absolutePath,
            out var failure,
            out _));

        Assert.Equal(SafeRelativePathFailure.None, failure);
        Assert.Equal(Path.GetFullPath(Path.Combine(baseDir, "sub", "brand.svg")), absolutePath);
    }

    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("\\server\\share\\file.ttf")]
    [InlineData("C:\\fonts\\file.ttf")]
    public void TryResolve_rejects_rooted_paths(string candidate)
    {
        if (!Path.IsPathRooted(candidate))
        {
            return;
        }

        Assert.False(SafeRelativePathResolver.TryResolve(
            _root,
            candidate,
            out _,
            out var failure,
            out _));
        Assert.Equal(SafeRelativePathFailure.Rooted, failure);
    }

    [Fact]
    public void TryResolve_rejects_parent_traversal_and_same_prefix_sibling_directories()
    {
        var baseDir = Path.Combine(_root, "logos");

        Assert.False(SafeRelativePathResolver.TryResolve(
            baseDir,
            "../outside.svg",
            out _,
            out var parentFailure,
            out _));
        Assert.Equal(SafeRelativePathFailure.EscapesRoot, parentFailure);

        // 验证末尾分隔符保护：根目录 logos 不能被 logos-escape 同前缀目录绕过。
        Assert.False(SafeRelativePathResolver.TryResolve(
            baseDir,
            "../logos-escape/brand.svg",
            out _,
            out var siblingFailure,
            out _));
        Assert.Equal(SafeRelativePathFailure.EscapesRoot, siblingFailure);
    }

    [Theory]
    [InlineData("sub/../file.png")]
    [InlineData("./file.png")]
    [InlineData("sub//file.png")]
    [InlineData("sub/file:stream.png")]
    public void TryResolve_strict_contained_rejects_dot_empty_or_colon_segments(string candidate)
    {
        Assert.False(SafeRelativePathResolver.TryResolve(
            _root,
            candidate,
            out _,
            out var failure,
            out _,
            SafeRelativePathOptions.StrictContained));
        Assert.Equal(SafeRelativePathFailure.InvalidSegment, failure);
    }

    [Fact]
    public void TryValidateRelativeSubdirectory_handles_empty_valid_rooted_and_escaping_inputs()
    {
        Assert.True(SafeRelativePathResolver.TryValidateRelativeSubdirectory(null, out var emptyDir, out var none));
        Assert.Null(emptyDir);
        Assert.Equal(SafeRelativePathFailure.None, none);

        Assert.True(SafeRelativePathResolver.TryValidateRelativeSubdirectory(" brands/sony ", out var nested, out _));
        Assert.Equal("brands/sony", nested);

        var rooted = OperatingSystem.IsWindows() ? @"C:\logos" : "/logos";
        Assert.False(SafeRelativePathResolver.TryValidateRelativeSubdirectory(rooted, out _, out var rootedFailure));
        Assert.Equal(SafeRelativePathFailure.Rooted, rootedFailure);

        Assert.False(SafeRelativePathResolver.TryValidateRelativeSubdirectory("a/../..", out _, out var escapeFailure));
        Assert.Equal(SafeRelativePathFailure.EscapesRoot, escapeFailure);
    }

    [Fact]
    public void FontRegistry_and_LogoRegistry_emit_expected_warnings_for_unsafe_paths()
    {
        var fontDir = Path.Combine(_root, "fonts");
        Directory.CreateDirectory(fontDir);
        var outsideFont = Path.Combine(_root, "outside.ttf");
        File.WriteAllBytes(outsideFont, [0, 1, 0, 0]);
        var rootedFont = Path.GetFullPath(outsideFont).Replace("\\", "\\\\");
        File.WriteAllText(
            Path.Combine(fontDir, "fonts.json"),
            $$"""
              {
                "version": 2,
                "defaultFontId": "font.escape-rel.regular",
                "families": {
                  "escape-rel": {
                    "name": "Escape Relative",
                    "variants": { "regular": { "weight": 400, "file": "../outside.ttf" } }
                  },
                  "escape-abs": {
                    "name": "Escape Absolute",
                    "variants": { "regular": { "weight": 400, "file": "{{rootedFont}}" } }
                  }
                }
              }
              """);

        var fontRegistry = new FontRegistry(new FontRegistryOptions(fontDir));
        Assert.Empty(fontRegistry.Resources);
        Assert.Contains(fontRegistry.Warnings,
            w => w.Code == FontRegistryWarningCode.InvalidFontEntry &&
                 w.Message.Contains("escapes the font directory"));
        Assert.Contains(fontRegistry.Warnings,
            w => w.Code == FontRegistryWarningCode.InvalidFontEntry
                 && w.Message.Contains("must use a path relative to the font directory"));

        var logoDir = Path.Combine(_root, "logos");
        Directory.CreateDirectory(logoDir);
        var outsideLogo = Path.Combine(_root, "outside.svg");
        File.WriteAllText(outsideLogo, """<svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"/>""");
        var rootedLogo = Path.GetFullPath(outsideLogo).Replace("\\", "\\\\");
        File.WriteAllText(
            Path.Combine(logoDir, "logos.json"),
            $$"""
              {
                "version": 4,
                "brands": [
                  { "name": "EscapingBrand", "symbol": "../outside.svg" },
                  { "name": "RootedBrand", "symbol": "{{rootedLogo}}" },
                  { "name": "BadSubdir", "dir": "../outside", "symbol": "a.svg" }
                ]
              }
              """);

        var logoRegistry = new LogoRegistry(new LogoRegistryOptions(logoDir));
        Assert.Empty(logoRegistry.Resources);
        Assert.Contains(logoRegistry.Warnings,
            w => w.Code == LogoRegistryWarningCode.InvalidLogoEntry
                 && w.Message.Contains("escapes the logo directory"));
        Assert.Contains(logoRegistry.Warnings,
            w => w.Code == LogoRegistryWarningCode.InvalidLogoEntry
                 && w.Message.Contains("must use a path relative to the logo directory"));
        Assert.Contains(logoRegistry.Warnings,
            w => w.Code == LogoRegistryWarningCode.InvalidLogoEntry
                 && w.Message.Contains("cannot escape the logo directory"));
    }
}
