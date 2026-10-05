using System.Text.Json.Serialization;

namespace Watermark.App.Models.Templates;

/// <summary>Content-driven rows with a label column, a value column, and an optional header.</summary>
public sealed class InfoBarLayout {
    public required InfoBarLayoutKind Type { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? HeaderItemId { get; init; }

    public decimal PaddingLogical { get; init; }

    public decimal HeaderGapLogical { get; init; }

    public CombinationHorizontalAlignment HeaderAlignment { get; init; } = CombinationHorizontalAlignment.Center;

    public CombinationHorizontalAlignment LabelAlignment { get; init; } = CombinationHorizontalAlignment.Start;

    public CombinationHorizontalAlignment ValueAlignment { get; init; } = CombinationHorizontalAlignment.Center;
}
