using System.Text.Json;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>九宫格叠加位置的一个方位选项，保留固定 3×3 空间排布与可选状态。</summary>
public sealed class GalleryAnchorOption(OverlayAnchor anchor, string label, bool isAllowed) : ViewModelBase
{
    private bool _isSelected;

    public OverlayAnchor Anchor
    {
        get;
    } = anchor;

    public string Value
    {
        get;
    } = anchor.ToString();

    public string Label
    {
        get;
    } = label;

    public bool IsAllowed
    {
        get;
    } = isAllowed;

    public bool IsSelected
    {
        get => _isSelected;
        internal set => SetProperty(ref _isSelected, value);
    }
}

/// <summary>将叠加层的 placement.anchor 映射为本地化 3×3 九宫格选项，替代通用属性树编辑器。</summary>
public sealed partial class GalleryFieldEditorViewModel
{
    private static readonly OverlayAnchor[] AnchorGridOrder =
    [
        OverlayAnchor.TopLeft, OverlayAnchor.TopCenter, OverlayAnchor.TopRight,
        OverlayAnchor.CenterLeft, OverlayAnchor.Center, OverlayAnchor.CenterRight,
        OverlayAnchor.BottomLeft, OverlayAnchor.BottomCenter, OverlayAnchor.BottomRight,
    ];

    private IReadOnlyList<GalleryAnchorOption>? _anchorOptions;

    public bool IsAnchorPicker => Field.Rule.Property == "placement.anchor";

    public IReadOnlyList<GalleryAnchorOption> AnchorOptions => _anchorOptions ??= BuildAnchorOptions();

    public GalleryAnchorOption? SelectedAnchor => AnchorOptions.FirstOrDefault(option => option.IsSelected);

    public string SelectedAnchorLabel => SelectedAnchor?.Label ?? "";

    public void SelectAnchor(GalleryAnchorOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        if (!IsEditable || !IsAnchorPicker || !option.IsAllowed)
        {
            return;
        }

        SetToolbarValue(option.Anchor);
        SyncAnchorSelection();
    }

    private IReadOnlyList<GalleryAnchorOption> BuildAnchorOptions()
    {
        if (!IsAnchorPicker)
        {
            return [];
        }

        var options = AnchorGridOrder.Select(anchor =>
        {
            var name  = anchor.ToString();
            var label = Text("StudioEnum_OverlayAnchor_" + name, name);
            var allow = !IsEditable || AllowsToolbarValue(anchor);
            return new GalleryAnchorOption(anchor, label, allow);
        }).ToArray();
        _anchorOptions = options;
        SyncAnchorSelection();
        return options;
    }

    internal OverlayAnchor? AnchorValue
    {
        get
        {
            try
            {
                return ReadBufferedValue() is OverlayAnchor anchor ? anchor : null;
            }
            catch (Exception exception) when (exception is InvalidOperationException or JsonException
                                                  or ArgumentException)
            {
                return null;
            }
        }
    }

    internal void SyncAnchorSelection()
    {
        if (_anchorOptions is not { } options)
        {
            return;
        }

        var current = AnchorValue;
        foreach (var option in options)
        {
            option.IsSelected = current is { } value && option.Anchor == value;
        }

        OnPropertyChanged(nameof(SelectedAnchor));
        OnPropertyChanged(nameof(SelectedAnchorLabel));
    }
}
