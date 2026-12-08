using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>
/// A horizontal stack whose children are all logos ("brand group") is edited as one Logo card:
/// the first logo, the stack separator and the second logo, with a swap between the two logos.
/// </summary>
public static class GalleryLogoGroup
{
    /// <summary>The card a field belongs to: a brand group's logos and separator share the group's target.</summary>
    public static CapabilityTarget CardTarget(TemplateDefinition? definition, CapabilityTarget target)
    {
        if (definition is null || target is not NodeCapabilityTarget node)
        {
            return target;
        }

        var group = GroupOf(definition, node.NodeId);
        return group is null || group.NodeId == node.NodeId ? target : node with { NodeId = group.NodeId };
    }

    /// <summary>The brand group containing (or being) the node, if any.</summary>
    public static ContainerNode? GroupOf(TemplateDefinition definition, string nodeId)
    {
        foreach (var bar in definition.InfoBars)
        {
            if (Find(bar.Root, nodeId, null) is { } group)
            {
                return group;
            }
        }

        return null;
    }

    private static ContainerNode? Find(DesignNode node, string nodeId, ContainerNode? parent)
    {
        if (node.NodeId == nodeId)
        {
            return IsGroup(node) ? (ContainerNode)node : parent is not null && IsGroup(parent) ? parent : null;
        }

        if (node is not ContainerNode container)
        {
            return null;
        }

        foreach (var child in container.Children)
        {
            if (Find(child.Node, nodeId, container) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    public static bool IsGroup(DesignNode node) => TemplateCapabilityCatalog.IsLogoGroup(node);
}

public sealed partial class GalleryObjectCardViewModel
{
    private ContainerNode? _logoGroup;

    /// <summary>The first logo of a brand group; for a single logo this is null and the logo is a normal graphic field.</summary>
    public GalleryFieldEditorViewModel? PrimaryLogoField
    {
        get;
        private set;
    }

    public GalleryFieldEditorViewModel? SecondaryLogoField
    {
        get;
        private set;
    }

    public GalleryFieldEditorViewModel? LogoSeparatorField
    {
        get;
        private set;
    }

    public bool HasLogoPair      => PrimaryLogoField is not null && SecondaryLogoField is not null;
    public bool HasLogoSeparator => HasLogoPair && LogoSeparatorField is not null;

    /// <summary>The separator only shows between two logos, so it is idle while the second one is off.</summary>
    public bool IsLogoSeparatorActive => SecondaryLogoField?.SelectedLogo is { IsNone: false };

    public RelayCommand? SwapLogosCommand
    {
        get;
        private set;
    }

    private void InitializeLogoPair(IReadOnlyList<GalleryFieldEditorViewModel> fields)
    {
        if (_definition is null || Target is not NodeCapabilityTarget target)
        {
            return;
        }

        _logoGroup = GalleryLogoGroup.GroupOf(_definition, target.NodeId);
        if (_logoGroup is null || _logoGroup.NodeId != target.NodeId)
        {
            return;
        }

        GalleryFieldEditorViewModel? Source(int index) => fields.FirstOrDefault(editor => editor.IsLogoPicker
            && editor.Field.Target is NodeCapabilityTarget node &&
            node.NodeId == _logoGroup.Children[index].Node.NodeId);

        PrimaryLogoField   = Source(0);
        SecondaryLogoField = Source(1);
        if (!HasLogoPair)
        {
            PrimaryLogoField = SecondaryLogoField = null;
            return;
        }

        LogoSeparatorField = fields.FirstOrDefault(editor => editor.IsSeparatorPicker
                                                             && editor.Field.Target is NodeCapabilityTarget node &&
                                                             node.NodeId == _logoGroup.NodeId);
        PrimaryLogoField!.LabelOverride   = Text("Gallery_FieldLogoPrimary", "Logo 1");
        SecondaryLogoField!.LabelOverride = Text("Gallery_FieldLogoSecondary", "Logo 2");
        if (LogoSeparatorField is not null)
        {
            LogoSeparatorField.LabelOverride = Text("Gallery_FieldSeparator", "Separator");
        }

        SwapLogosCommand = new RelayCommand(SwapLogos, CanSwapLogos);
    }

    private bool IsLogoPairField(GalleryFieldEditorViewModel editor) =>
        ReferenceEquals(editor, PrimaryLogoField) || ReferenceEquals(editor, SecondaryLogoField) ||
        ReferenceEquals(editor, LogoSeparatorField);

    private bool CanSwapLogos() => PrimaryLogoField is { IsEditable: true } first &&
                                   SecondaryLogoField is { IsEditable: true } second
                                   && first.SelectedLogo is { } a && second.SelectedLogo is { } b &&
                                   (a.Mode != b.Mode || a.AssetId != b.AssetId);

    /// <summary>Exchanges the two logo values; the layout keeps its order, so "automatic" can sit on either side.</summary>
    private void SwapLogos()
    {
        if (!CanSwapLogos())
        {
            return;
        }

        var first  = PrimaryLogoField!.SelectedLogo!;
        var second = SecondaryLogoField!.SelectedLogo!;
        PrimaryLogoField.SelectedLogo = PrimaryLogoField.LogoOptions.FirstOrDefault(option =>
            option.Mode == second.Mode && option.AssetId == second.AssetId);
        SecondaryLogoField.SelectedLogo = SecondaryLogoField.LogoOptions.FirstOrDefault(option =>
            option.Mode == first.Mode && option.AssetId == first.AssetId);
    }

    /// <summary>"Automatic · Sony | ZEISS": both logos joined by the chosen separator.</summary>
    private string? LogoPairPreview
    {
        get
        {
            if (!HasLogoPair)
            {
                return null;
            }

            var first = LogoPreview(PrimaryLogoField!);
            if (SecondaryLogoField!.SelectedLogo is not { IsNone: false } second)
            {
                return first;
            }

            var glyph = LogoSeparatorField?.SelectedSeparator?.Value switch
            {
                LineSeparator { Width: > 0 } => " | ",
                CrossSeparator => " × ",
                DotSeparator => " · ",
                GlyphSeparator { Text: var text } => " " + text + " ",
                _ => " ",
            };
            return first + glyph + (second.IsAutomatic ? LogoPreview(SecondaryLogoField) : second.Label);
        }
    }

    private string? LogoPreview(GalleryFieldEditorViewModel graphic)
    {
        if (graphic.IsRegisteredGraphic)
        {
            return graphic.SelectedAsset?.Label ?? graphic.SelectedMode.Label;
        }

        if (graphic.SelectedMode.Value != "auto")
        {
            return graphic.SelectedMode.Label;
        }

        var brand = graphic.SelectedLogo?.Detail ?? Preview(Models.Images.MetadataFieldNames.CameraMake);
        return brand is null ? graphic.SelectedMode.Label : graphic.SelectedMode.Label + " · " + brand;
    }

    private void NotifyLogoPair()
    {
        OnPropertyChanged(nameof(IsLogoSeparatorActive));
        SwapLogosCommand?.NotifyCanExecuteChanged();
    }
}
