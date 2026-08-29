using Watermark.App.Models.Exporting;

namespace Watermark.App.Services.Exporting;

public interface IImageExportService {
    Task<ExportResult> ExportAsync(
        ExportJob job,
        IProgress<ExportProgress>? progress,
        CancellationToken cancellationToken);
}
