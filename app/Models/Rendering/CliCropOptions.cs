namespace Parergon.App.Models.Rendering;

/// <summary>
/// CLI render 与 native-review-request 共享的裁剪与成片补白选项（纯领域模型，零 UI 依赖）。
/// </summary>
public sealed record CliCropOptions(
    CropAspectPreset? AspectPreset = null,
    CropOrientationMode Orientation = CropOrientationMode.Auto,
    NormalizedCropRect? ExplicitRegion = null,
    bool PadCanvasToCrop = false)
{
    public bool HasEffect => AspectPreset is not null || ExplicitRegion is not null || PadCanvasToCrop;
}
