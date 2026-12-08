using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>The editor blocks an inspector card is composed of, in display order.</summary>
public enum GalleryEditorBlockKind
{
    Visibility,
    TextContent,
    Graphic,
    Typography,
    Arrangement,
    Box,
    Size,
    Placement,
    Other
}

/// <summary>
/// Maps each capability property to the block that edits it. Cards are assembled from
/// whichever blocks the template's exposed properties fall into, so a template that exposes
/// a different set of properties gets a different card without view changes. A property
/// without an entry falls back by prefix, then to <see cref="GalleryEditorBlockKind.Other"/>,
/// whose generic editor keeps it reachable.
/// </summary>
public static class GalleryEditorBlockRegistry
{
    private static readonly Dictionary<string, GalleryEditorBlockKind> Properties = new(StringComparer.Ordinal)
    {
        ["node.enabled"]                = GalleryEditorBlockKind.Visibility,
        ["text.content"]                = GalleryEditorBlockKind.TextContent,
        ["graphic.source"]              = GalleryEditorBlockKind.Graphic,
        ["graphic.tint"]                = GalleryEditorBlockKind.Graphic,
        ["graphic.opacity"]             = GalleryEditorBlockKind.Graphic,
        ["text.font.familyId"]          = GalleryEditorBlockKind.Typography,
        ["text.font.fallbackFamilyIds"] = GalleryEditorBlockKind.Typography,
        ["text.font.weight"]            = GalleryEditorBlockKind.Typography,
        ["text.font.slant"]             = GalleryEditorBlockKind.Typography,
        ["text.fontSize"]               = GalleryEditorBlockKind.Typography,
        ["text.foreground"]             = GalleryEditorBlockKind.Typography,
        ["text.align"]                  = GalleryEditorBlockKind.Typography,
        ["text.lineHeight"]             = GalleryEditorBlockKind.Typography,
        ["stack.direction"]             = GalleryEditorBlockKind.Arrangement,
        ["stack.crossAlign"]            = GalleryEditorBlockKind.Arrangement,
        ["stack.gap"]                   = GalleryEditorBlockKind.Arrangement,
        ["stack.separator"]             = GalleryEditorBlockKind.Arrangement,
        ["container.padding"]           = GalleryEditorBlockKind.Box,
        ["container.background"]        = GalleryEditorBlockKind.Box,
        ["container.border"]            = GalleryEditorBlockKind.Box,
        ["container.radius"]            = GalleryEditorBlockKind.Box,
        ["node.size.width"]             = GalleryEditorBlockKind.Size,
        ["node.size.height"]            = GalleryEditorBlockKind.Size,
    };

    public static GalleryEditorBlockKind KindOf(string property)
    {
        if (Properties.TryGetValue(property, out var kind))
        {
            return kind;
        }

        foreach (var (prefix, fallback) in Prefixes)
        {
            if (property.StartsWith(prefix, StringComparison.Ordinal))
            {
                return fallback;
            }
        }

        return GalleryEditorBlockKind.Other;
    }

    private static readonly (string Prefix, GalleryEditorBlockKind Kind)[] Prefixes =
    [
        ("placement.", GalleryEditorBlockKind.Placement),
        ("text.", GalleryEditorBlockKind.Typography),
        ("graphic.", GalleryEditorBlockKind.Graphic),
        ("container.", GalleryEditorBlockKind.Box),
        ("stack.", GalleryEditorBlockKind.Arrangement),
        ("formatting.", GalleryEditorBlockKind.TextContent),
        ("node.size.", GalleryEditorBlockKind.Size),
    ];

    /// <summary>Layout blocks are rarely adjusted per photo, so they start folded.</summary>
    public static bool IsCollapsible(GalleryEditorBlockKind kind) =>
        kind is GalleryEditorBlockKind.Box or GalleryEditorBlockKind.Size or GalleryEditorBlockKind.Placement
            or GalleryEditorBlockKind.Other;

    public static string Title(GalleryEditorBlockKind kind, ILocalizationService localization) => kind switch
    {
        GalleryEditorBlockKind.Visibility => localization.Get("Gallery_BlockVisibility", "Visibility"),
        GalleryEditorBlockKind.TextContent => localization.Get("Gallery_ObjectContent", "Content"),
        GalleryEditorBlockKind.Graphic => localization.Get("Gallery_BlockGraphic", "Graphic"),
        GalleryEditorBlockKind.Typography => localization.Get("Gallery_TextAppearance", "Text appearance"),
        GalleryEditorBlockKind.Arrangement => localization.Get("Gallery_BlockArrangement", "Arrangement"),
        GalleryEditorBlockKind.Box => localization.Get("Gallery_BlockBox", "Container"),
        GalleryEditorBlockKind.Size => localization.Get("Gallery_BlockSize", "Size"),
        GalleryEditorBlockKind.Placement => localization.Get("Gallery_BlockPlacement", "Placement"),
        _ => localization.Get("Gallery_InspectorAdvanced", "Advanced"),
    };
}

/// <summary>
/// A block of generic field editors. Typography is not one of these: its fields are drawn by
/// the card's compact toolbar, with any remaining typography fields listed under it.
/// </summary>
public sealed class GalleryFieldsBlockViewModel : ViewModelBase
{
    private bool _isExpanded;

    internal GalleryFieldsBlockViewModel(GalleryEditorBlockKind kind, IReadOnlyList<GalleryFieldEditorViewModel> fields,
        string title)
    {
        Kind          = kind;
        Fields        = fields;
        Title         = title;
        IsCollapsible = GalleryEditorBlockRegistry.IsCollapsible(kind);
        _isExpanded   = !IsCollapsible;
    }

    public GalleryEditorBlockKind Kind
    {
        get;
    }

    public IReadOnlyList<GalleryFieldEditorViewModel> Fields
    {
        get;
    }

    public string Title
    {
        get;
    }

    public bool IsCollapsible
    {
        get;
    }

    public bool IsInline => !IsCollapsible;

    /// <summary>A single always-open field is labelled by the field itself; a block title would repeat it.</summary>
    public bool ShowHeader => IsInline && Fields.Count > 1;

    /// <summary>Each field is drawn once: inline blocks list it directly, collapsible ones inside their expander.</summary>
    public IReadOnlyList<GalleryFieldEditorViewModel> InlineFields => IsInline ? Fields : [];

    public IReadOnlyList<GalleryFieldEditorViewModel> CollapsibleFields => IsCollapsible ? Fields : [];

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }
}
