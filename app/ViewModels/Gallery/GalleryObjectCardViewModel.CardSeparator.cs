using System.Text.Json;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>
/// A card that holds a logo and other objects still offers its stack separator. The card has only one
/// separator, so the control applies to every gap. It stays hidden until the card has spacing to put a
/// separator in, or a separator already exists and must remain reachable to inspect and reset.
/// </summary>
public sealed partial class GalleryObjectCardViewModel
{
    private GalleryFieldEditorViewModel? _cardGapField;

    /// <summary>The separator of a card with a logo and other objects; a pure logo pair uses its own inline row.</summary>
    public GalleryFieldEditorViewModel? CardSeparatorField
    {
        get;
        private set;
    }

    public bool HasCardSeparator => CardSeparatorField is not null;

    /// <summary>True while the card has spacing, or a separator that must stay visible to be reset.</summary>
    public bool ShowCardSeparator => CardSeparatorField is not null
                                     && (CurrentCardGap > 0 || CurrentCardSeparator is not null ||
                                         IsMixedCardSeparatorState);

    /// <summary>With several photos selected, another photo's spacing or separator keeps the control reachable.</summary>
    private bool IsMixedCardSeparatorState => _cardGapField?.IsMixed == true || CardSeparatorField?.IsMixed == true;

    private void InitializeCardSeparator(IReadOnlyList<GalleryFieldEditorViewModel> fields)
    {
        if (HasLogoPair || Target is not NodeCapabilityTarget target)
        {
            return;
        }

        if (FindNode(target.NodeId) is not ContainerNode container || !TemplateCapabilityCatalog.IsLogoCard(container))
        {
            return;
        }

        CardSeparatorField = fields.FirstOrDefault(editor => editor.IsSeparatorPicker
                                                             && editor.Field.Target is NodeCapabilityTarget node &&
                                                             node.NodeId == target.NodeId);
        if (CardSeparatorField is null)
        {
            return;
        }

        _cardGapField = fields.FirstOrDefault(editor => editor.Field.Rule.Property == "stack.gap"
                                                        && editor.Field.Target is NodeCapabilityTarget node &&
                                                        node.NodeId == target.NodeId);
        RefreshCardSeparator();
    }

    private void RefreshCardSeparator()
    {
        if (CardSeparatorField is null)
        {
            return;
        }

        CardSeparatorField.IsCardSeparatorVisible = ShowCardSeparator;
        OnPropertyChanged(nameof(ShowCardSeparator));
    }

    private double CurrentCardGap
    {
        get
        {
            try
            {
                if (_cardGapField?.ReadBufferedValue() is double gap)
                {
                    return gap;
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException or JsonException
                                                  or ArgumentException)
            {
            }

            return Target is NodeCapabilityTarget target &&
                   FindNode(target.NodeId) is ContainerNode { Layout: StackLayout stack }
                ? stack.Gap
                : 0;
        }
    }

    private SeparatorSpec? CurrentCardSeparator
    {
        get
        {
            try
            {
                return CardSeparatorField?.ReadBufferedValue() as SeparatorSpec;
            }
            catch (Exception exception) when (exception is InvalidOperationException or JsonException
                                                  or ArgumentException)
            {
                return null;
            }
        }
    }
}
