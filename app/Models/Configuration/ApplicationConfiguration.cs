using Parergon.App.Models.Exporting;
using Parergon.App.Models.Native;
using Parergon.App.Services.Exporting;

namespace Parergon.App.Models.Configuration;

/// <summary>Application-wide policy. New templates take their design from a starting layout, not from here.</summary>
public sealed record ApplicationConfiguration
{
    public int SchemaVersion
    {
        get;
        init;
    } = 1;

    public GlobalConfiguration Global
    {
        get;
        init;
    } = new();

    public ExportConfiguration Export
    {
        get;
        init;
    } = new();
}

public sealed record GlobalConfiguration
{
    public bool CameraModelSymbols
    {
        get;
        init;
    }
}

public sealed record ExportConfiguration
{
    public string? DefaultOutputFolder
    {
        get;
        init;
    }

    public OutputFormatMode DefaultFormatMode
    {
        get;
        init;
    } = OutputFormatMode.Auto;

    public int DefaultJpegQuality
    {
        get;
        init;
    } = NativeRenderContract.DefaultJpegQuality;

    public bool AppendSuffix
    {
        get;
        init;
    } = true;

    public string OutputSuffix
    {
        get;
        init;
    } = OutputPathPlanner.DefaultFileNameSuffix;

    public bool SkipExportDialog
    {
        get;
        init;
    }
}
