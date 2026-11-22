using Parergon.App.Models.Images;
using Parergon.App.Services.Images;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class ExifToolProcessTests
{
    [Theory]
    [InlineData(true, "win_x64", "exiftool.exe")]
    [InlineData(false, "perl", "exiftool.pl")]
    public void Default_runtime_is_resolved_inside_the_application_directory(
        bool isWindows, string runtime, string entryPoint)
    {
        var baseDirectory = Path.GetFullPath(Path.Combine("Application 中文", "Contents", "MacOS"));

        var path = ExifToolProcess.ResolveDefaultExecutablePath(baseDirectory, isWindows);

        Assert.Equal(Path.Combine(baseDirectory, "tools", "exiftool-13.59", runtime, entryPoint), path);
    }

    [Fact]
    public void Perl_script_is_passed_as_one_argument_to_the_absolute_system_interpreter()
    {
        var scriptPath = Path.GetFullPath(Path.Combine("Application 中文 #1", "tools", "exiftool.pl"));
        var startInfo  = new ExifToolProcess(scriptPath).CreateStartInfo();

        Assert.Equal("/usr/bin/perl", startInfo.FileName);
        Assert.Equal(scriptPath, startInfo.ArgumentList[0]);
        Assert.False(startInfo.UseShellExecute);
        Assert.True(startInfo.RedirectStandardInput);
        Assert.Equal(new[] { "-@", "-" }, startInfo.ArgumentList.TakeLast(2));
        Assert.Equal("utf-8", startInfo.StandardInputEncoding!.WebName);
        Assert.Equal("utf-8", startInfo.StandardOutputEncoding!.WebName);
        Assert.Equal("utf-8", startInfo.StandardErrorEncoding!.WebName);
        Assert.Contains("filename=UTF8", startInfo.ArgumentList);
        Assert.Equal("C", startInfo.Environment["LC_ALL"]);
    }

    [Fact]
    public void Windows_executable_keeps_the_direct_launch_contract()
    {
        var executablePath = Path.GetFullPath(Path.Combine("Application 中文", "exiftool.exe"));
        var startInfo      = new ExifToolProcess(executablePath).CreateStartInfo();

        Assert.Equal(executablePath, startInfo.FileName);
        Assert.Equal("-a", startInfo.ArgumentList[0]);
        Assert.False(startInfo.UseShellExecute);
        Assert.Equal(new[] { "-@", "-" }, startInfo.ArgumentList.TakeLast(2));
    }

    [Theory]
    [InlineData("exiftool.exe")]
    [InlineData("exiftool.pl")]
    public void Missing_runtime_returns_an_explicit_warning_without_fabricating_metadata(string entryPoint)
    {
        var missingPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), entryPoint);
        var source      = new ExifToolImageMetadataSource(new ExifToolProcess(missingPath));

        var metadata = source.Read(new ImageMetadataReadRequest(
            ReadOnlyMemory<byte>.Empty, ImageFileFormat.Jpeg, "photo.jpg", Path.GetFullPath("photo.jpg")));

        Assert.Null(metadata.CameraModel);
        Assert.Null(metadata.Iso);
        Assert.Empty(metadata.RawTags);
        Assert.Contains("ExifTool executable was not deployed", Assert.Single(metadata.Warnings),
            StringComparison.Ordinal);
    }
}
