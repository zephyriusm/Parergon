using Watermark.App.Models.Templates;

namespace Watermark.App.Models.WatermarkEditing;

/// <summary>
/// Uncommitted Content Inspector state. Draft objects are UI/session data only;
/// they are never serialized into RuntimeTemplateOverrides or sent to Native.
/// </summary>
public sealed class ContentSectionDraft {
    public List<ContentInfoBarDraft> InfoBars { get; init; } = [];

    public ContentSectionDraft Clone() {
        return new ContentSectionDraft {
            InfoBars = InfoBars
                .Select(static infoBar => infoBar.Clone())
                .ToList(),
        };
    }
}

public sealed class ContentInfoBarDraft {
    public required string InfoBarId { get; init; }

    public required string DisplayName { get; init; }

    public required SeparatorOverride DefaultSeparator { get; init; }

    public List<ContentSlotDraft> Slots { get; init; } = [];

    public ContentInfoBarDraft Clone() {
        return new ContentInfoBarDraft {
            InfoBarId = InfoBarId,
            DisplayName = DisplayName,
            DefaultSeparator = ContentSeparatorClone(DefaultSeparator),
            Slots = Slots
                .Select(static slot => slot.Clone())
                .ToList(),
        };
    }

    private static SeparatorOverride ContentSeparatorClone(
        SeparatorOverride separator) {
        ArgumentNullException.ThrowIfNull(separator);
        return new SeparatorOverride(separator.Mode, separator.Value);
    }
}

public sealed class ContentSlotDraft {
    public required WatermarkPropertyTarget Target { get; init; }

    public required TextContent Content { get; init; }

    public required ContentMode Mode { get; init; }

    public required SeparatorOverride Separator { get; init; }

    public required bool IsActive { get; init; }

    public ContentSlotDraft Clone() {
        return new ContentSlotDraft {
            Target = Target with { },
            Content = TextContentUtilities.Clone(Content),
            Mode = Mode,
            Separator = new SeparatorOverride(Separator.Mode, Separator.Value),
            IsActive = IsActive,
        };
    }
}
