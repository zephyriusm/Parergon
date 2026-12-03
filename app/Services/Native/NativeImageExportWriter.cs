using System.Runtime.InteropServices;
using Parergon.App.Models.Native;

namespace Parergon.App.Services.Native;

public sealed class NativeImageExportWriter
{
    private readonly NativeRenderContractSerializer _serializer;

    public NativeImageExportWriter(NativeRenderContractSerializer serializer)
    {
        _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
    }

    public void Write(NativeRenderRequest request, int? orientation)
    {
        ArgumentNullException.ThrowIfNull(request);

        var requestUtf8 = _serializer.SerializeUtf8(request);
        var requestPin  = GCHandle.Alloc(requestUtf8, GCHandleType.Pinned);
        try
        {
            var rawRequest = new NativeExportFileRequestRaw
            {
                Orientation           = NativeImageOrientationMapper.Map(orientation),
                RenderRequestJsonUtf8 = Marshal.UnsafeAddrOfPinnedArrayElement(requestUtf8, 0),
                RenderRequestJsonSize = checked((ulong)requestUtf8.Length),
            };
            var status = NativeExportFileInterop.ExportRenderedFile(in rawRequest);
            if (status != NativeExportFileStatus.Success)
            {
                var nativeDetail = NativeDiagnosticsInterop.GetLastRendererError();
                throw new NativeImageExportException(status, request.Output.Path, nativeDetail);
            }
        }
        finally
        {
            requestPin.Free();
        }
    }
}

public sealed class NativeImageExportException : Exception
{
    public NativeImageExportException(
        NativeExportFileStatus status,
        string outputPath,
        string? nativeDetail = null)
        : base(CreateMessage(status, outputPath, nativeDetail))
    {
        Status       = status;
        OutputPath   = outputPath;
        NativeDetail = string.IsNullOrWhiteSpace(nativeDetail) ? null : nativeDetail.Trim();
    }

    public string OutputPath
    {
        get;
    }

    public NativeExportFileStatus Status
    {
        get;
    }

    public string? NativeDetail
    {
        get;
    }

    private static string CreateMessage(
        NativeExportFileStatus status,
        string outputPath,
        string? nativeDetail)
    {
        var baseMessage = status switch
        {
            NativeExportFileStatus.InvalidContract => "The native export request is invalid.",
            NativeExportFileStatus.InputFailed => "The source image could not be decoded.",
            NativeExportFileStatus.RenderFailed => "The watermark composition could not be rendered.",
            NativeExportFileStatus.EncodeFailed => "The rendered image could not be encoded.",
            NativeExportFileStatus.OutputExists => $"The output file already exists: {outputPath}",
            NativeExportFileStatus.OutputWriteFailed => $"The output file could not be written: {outputPath}",
            NativeExportFileStatus.Overflow => "The exported image is too large.",
            NativeExportFileStatus.AllocationFailed => "There is not enough memory to export the image.",
            _ => $"Native export failed with status {status}.",
        };

        if (string.IsNullOrWhiteSpace(nativeDetail)
            || status == NativeExportFileStatus.OutputExists)
        {
            return baseMessage;
        }

        var trimmed = nativeDetail.Trim();
        return baseMessage.Contains(trimmed, StringComparison.Ordinal)
            ? baseMessage
            : $"{baseMessage} ({trimmed})";
    }
}
