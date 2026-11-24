using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels;

/// <summary>
/// The inspector for the selected object, grouped like a Gallery card: content, text style,
/// arrangement, then box · size · position and the raw “Advanced” properties.
/// </summary>
public sealed partial class StudioWorkspaceViewModel
{
    private readonly Services.Fonts.FontRegistry?         _fonts;
    private          StudioTextStyleEditorViewModel?      _textStyleEditor;
    private          IReadOnlyList<StudioPropertyOption>? _familyOptions;
    private          int                                  _selectedInspectorTab;

    /// <summary>Font, weight, italic, size, colour, alignment and line height of the selected text or container.</summary>
    public StudioTextStyleEditorViewModel? TextStyleEditor => _textStyleEditor;

    public bool HasTextStyle => _textStyleEditor is not null;

    /// <summary>The selected object as the inspector heads it: “Model · Card”.</summary>
    public string InspectorTitle => SelectedNode is { } node ? node.Name + " · " + node.KindLabel
        : IsCanvasSelected ? Text("Studio_CanvasNode", "Whole layout") : "";

    public bool HasInspectorTitle => InspectorTitle.Length != 0;

    /// <summary>The inspector has a single design page; the index is kept for callers that reset it.</summary>
    public int SelectedInspectorTab
    {
        get => _selectedInspectorTab;
        set => SetProperty(ref _selectedInspectorTab, value);
    }

    public bool HasContentGroup => HasContentEditor;

    private StudioObjectPanelViewModel?          _objectPanel;
    private IReadOnlyList<StudioPropertyOption>? _logoOptions;

    /// <summary>The selected object's own short panel: what an author sets for an object of its kind.</summary>
    public StudioObjectPanelViewModel? ObjectPanel => _objectPanel;

    private IReadOnlyList<StudioPropertyOption> LogoOptions => _logoOptions ??= _logos is null
        ? []
        :
        [
            .. _logos.Resources.Where(resource => resource.IsAvailable).Select(resource =>
                new StudioPropertyOption(resource.Id, resource.DisplayName))
        ];

    /// <summary>
    /// The selected info bar's thickness and inset in one line. They are set in the whole layout, beside the
    /// frame, so the bar and the borders can be judged together.
    /// </summary>
    public string InfoBarSizeSummary
    {
        get
        {
            if (SelectedNode is not { IsRoot: true } root || !HasDraft ||
                _activeDraft!.WorkingDefinition.FindBar(root.InfoBarId) is not { } bar)
            {
                return "";
            }

            string Du(double value) => value.ToString("0.##", _localization.Culture);

            string Axis(AxisSize size) => size switch
            {
                FixedAxisSize { Value: AbsoluteLength length } => string.Format(_localization.Culture,
                    Text("Studio_SizeSummaryFixed", "fixed {0}"), Du(length.Value)),
                ContentAxisSize content => Text("Studio_SizeSummaryContent", "fits content")
                                           + (content.Min is AbsoluteLength { Value: > 0 } min
                                               ? string.Format(_localization.Culture,
                                                   Text("Studio_SizeSummaryMin", ", at least {0}"), Du(min.Value))
                                               : "")
                                           + (content.Max is AbsoluteLength max
                                               ? string.Format(_localization.Culture,
                                                   Text("Studio_SizeSummaryMax", ", at most {0}"), Du(max.Value))
                                               : ""),
                _ => Text("Studio_SizeCustom", "Defined in the template file"),
            };

            var size = bar is FrameInfoBar frame
                ? Text("Studio_BarThickness", "Thickness") + "：" + Axis(frame.Thickness)
                : bar is OverlayInfoBar overlay
                    ? Text("Studio_PanelWidth", "Width") + "：" + Axis(overlay.Width) + " · " +
                      Text("Studio_PanelHeight", "Height") + "：" + Axis(overlay.Height)
                    : "";
            var inset = bar.Inset;
            var spacing = inset.Left == inset.Right && inset.Top == inset.Bottom
                ? string.Format(_localization.Culture,
                    Text("Studio_InsetSummary", "inset {0} at the sides, {1} above and below"), Du(inset.Left),
                    Du(inset.Top))
                : string.Format(_localization.Culture, Text("Studio_InsetSummaryFull", "inset {0} / {1} / {2} / {3}"),
                    Du(inset.Top), Du(inset.Right), Du(inset.Bottom), Du(inset.Left));
            return size + " · " + spacing;
        }
    }

    /// <summary>A stack that is not an info bar root and not inside a card can be marked as one Gallery card.</summary>
    public bool CanToggleCard =>
        SelectedNode is { IsRoot: false, Node: ContainerNode { Layout: StackLayout } } && !ParentInCard;

    /// <summary>Whether the selected container is one card in Gallery: its objects become the card's rows.</summary>
    public bool IsSelectedCard
    {
        get => SelectedNode?.IsCard == true;
        set
        {
            if (!CanToggleCard || value == IsSelectedCard)
            {
                return;
            }

            var id = SelectedNode!.NodeId;
            RunStructureEdit(capture =>
                value
                    ? _structureEditor.CombineAsCard(capture.Definition, [id])
                    : _structureEditor.SplitCard(capture.Definition, id, dissolve: false));
            OnPropertyChanged();
        }
    }

    private void RefreshObjectPanel(StudioNodeViewModel? node)
    {
        var buffered = node is not null && _activeDraft?.InputBuffers.Keys.Any(key =>
                key.StartsWith(StudioObjectPanelViewModel.InputPrefix + node.NodeId + ".", StringComparison.Ordinal)) ==
            true;
        var bar = node is { IsRoot: true } && HasDraft ? _activeDraft!.WorkingDefinition.FindBar(node.InfoBarId) : null;
        var parentDirection = node is not null && HasDraft
            ? FindParentStackDirection(_activeDraft!.WorkingDefinition, node.NodeId)
            : null;
        if (node is null)
        {
            _objectPanel = null;
        }
        else if (buffered || _objectPanel?.TryRebase(node.Node, bar, parentDirection) != true)
        {
            _objectPanel = new StudioObjectPanelViewModel(node.Node, LogoOptions, SetInput, _activeDraft?.InputBuffers,
                _localization, bar, () => MeasureNodeSize(node.Node.NodeId), parentDirection);
        }

        foreach (var name in new[]
                 {
                     nameof(ObjectPanel), nameof(InfoBarSizeSummary), nameof(CanToggleCard), nameof(IsSelectedCard)
                 })
        {
            OnPropertyChanged(name);
        }
    }

    private static StackDirection? FindParentStackDirection(TemplateDefinition definition, string nodeId)
    {
        foreach (var bar in definition.InfoBars)
        {
            if (FindParentStackDirection(bar.Root, nodeId) is { } direction)
            {
                return direction;
            }
        }

        return null;
    }

    private static StackDirection? FindParentStackDirection(DesignNode current, string nodeId)
    {
        if (current is not ContainerNode container)
        {
            return null;
        }

        foreach (var child in container.Children)
        {
            if (child.Node.NodeId == nodeId)
            {
                return (container.Layout as StackLayout)?.Direction;
            }

            if (FindParentStackDirection(child.Node, nodeId) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private GalleryFieldEditorViewModel? _contentEditor;
    private string?                      _contentEditorNodeId;

    /// <summary>
    /// The selected text's content as ordered chips: photo fields and typed text. It is the same editor a
    /// Gallery text card uses, so what the author arranges here is what the Gallery user sees.
    /// </summary>
    public GalleryFieldEditorViewModel? ContentEditor => _contentEditor;

    public bool HasContentEditor => _contentEditor is not null;

    private static string ContentKey(string nodeId) => "studio.node." + nodeId + ".content";

    private static string ContentJson(DesignTextContent content) =>
        System.Text.Json.JsonSerializer.Serialize(content,
            Services.Templates.Documents.TemplateDocumentSerializer.Options);

    private void RefreshContentEditor(StudioNodeViewModel? node)
    {
        if (node?.Node is not TextNode text || _activeDraft is null)
        {
            DropContentEditor();
        }
        else
        {
            var published = ContentJson(text.Content);
            var buffered = _activeDraft.InputBuffers.TryGetValue(ContentKey(node.NodeId), out var pending)
                ? pending
                : null;
            if (_contentEditor is not null && _contentEditorNodeId == node.NodeId &&
                _contentEditor.ContentState == (buffered ?? published))
            {
                // The same object after a publish keeps its chips, so the chip being typed in keeps focus.
                if (buffered is null)
                {
                    _contentEditor.AcceptCommittedValue(
                        new Models.Templates.Gallery.GalleryValue<DesignTextContent>(text.Content));
                }
            }
            else
            {
                DropContentEditor();
                var definition = _activeDraft.WorkingDefinition;
                var rule = TemplateCapabilityCatalog.Derive(definition).Rules.First(rule =>
                    rule.Property == "text.content"
                    && rule.Target is NodeCapabilityTarget target && target.NodeId == node.NodeId);
                _contentEditor = new GalleryFieldEditorViewModel(
                    new Models.Templates.Gallery.GalleryEditableField(rule.Target, rule),
                    new Models.Templates.Gallery.GalleryValue<DesignTextContent>(text.Content), _ => Task.CompletedTask,
                    _ => Task.CompletedTask,
                    _localization, _logos, definition, _fonts) { ShowsFieldExamples = true };
                if (buffered is not null)
                {
                    _contentEditor.RestoreContentState(buffered);
                }

                _contentEditorNodeId           =  node.NodeId;
                _contentEditor.PropertyChanged += OnContentEditorChanged;
            }
        }

        OnPropertyChanged(nameof(ContentEditor));
        OnPropertyChanged(nameof(HasContentEditor));
    }

    private void DropContentEditor()
    {
        if (_contentEditor is not null)
        {
            _contentEditor.PropertyChanged -= OnContentEditorChanged;
        }

        _contentEditor       = null;
        _contentEditorNodeId = null;
    }

    private void OnContentEditorChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GalleryFieldEditorViewModel.IsDirty) || !ReferenceEquals(sender, _contentEditor)
                                                                          || _contentEditorNodeId is not { } id ||
                                                                          SelectedNode?.Node is not TextNode text ||
                                                                          SelectedNode.NodeId != id)
        {
            return;
        }

        SetInput(ContentKey(id), _contentEditor!.ContentState, ContentJson(text.Content));
    }

    private IReadOnlyList<StudioPropertyOption> FamilyOptions => _familyOptions ??= _fonts is null
        ? []
        :
        [
            .. GalleryFieldEditorViewModel
                .FontFamilyOptionsFor(_fonts.Resources.Where(resource => resource.IsAvailable))
                .Select(option => new StudioPropertyOption(option.Value, option.Label))
        ];

    private void RefreshTextStyleEditor(StudioNodeViewModel? node)
    {
        var styled = node?.Node is TextNode or ContainerNode;
        var buffered = node is not null &&
                       _activeDraft?.InputBuffers.ContainsKey(StudioTextStyleEditorViewModel.InputPrefix +
                                                              node.NodeId) == true;
        var bar = styled && HasDraft ? _activeDraft!.WorkingDefinition.FindBar(node!.InfoBarId) : null;
        if (!styled || bar is null)
        {
            _textStyleEditor = null;
        }
        else
        {
            var (parent, shared) =
                StudioTextStyleEditorViewModel.Context(_activeDraft!.WorkingDefinition, bar, node!.NodeId);
            var room = ParagraphAlignmentRoom.Has(bar, node.NodeId);
            if (buffered || _textStyleEditor?.TryRebase(node.Node, parent, shared, room) != true)
            {
                _textStyleEditor = new StudioTextStyleEditorViewModel(node.Node, parent, shared, FamilyOptions,
                    _fonts is null ? [] : [.. _fonts.Resources.Where(resource => resource.IsAvailable)], SetInput,
                    _activeDraft.InputBuffers, _localization, room);
            }
        }

        OnPropertyChanged(nameof(TextStyleEditor));
        OnPropertyChanged(nameof(HasTextStyle));
    }

    /// <summary>Refreshes the whole layout's panel and the inspector's title.</summary>
    private void RefreshDesignTab()
    {
        OnPropertyChanged(nameof(HasContentGroup));
        RefreshCanvas();
        OnPropertyChanged(nameof(InspectorTitle));
        OnPropertyChanged(nameof(HasInspectorTitle));
    }
}
