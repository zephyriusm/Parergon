using System.Text.RegularExpressions;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>
/// How Gallery names an object's card. Studio's card preview uses the same names, so the author
/// sees there what the user will see.
/// </summary>
internal static partial class GalleryCardNames
{
    /// <summary>
    /// The template's name for the object, then the rules' group name, then a name for the rows of a
    /// composite card, then one read from the text's fields or words, then the object's kind.
    /// </summary>
    internal static string? Of(DesignNode? node, string? displayGroup, bool isLogoGroup,
        Func<string>? composite, ILocalizationService localization)
    {
        if (!string.IsNullOrWhiteSpace(node?.DisplayName))
        {
            return node.DisplayName;
        }

        if (!string.IsNullOrWhiteSpace(displayGroup))
        {
            return displayGroup;
        }

        if (composite is not null)
        {
            return composite();
        }

        if (node is TextNode text)
        {
            if (Fields(text.Content, localization) is { } fields)
            {
                return fields;
            }

            var literal = string.Join(" ",
                text.Content.Segments.OfType<LiteralSegment>().Select(segment => segment.Value));
            if (literal.Length != 0)
            {
                return literal.Length > 28 ? literal[..28] + "…" : literal;
            }
        }

        return node switch
        {
            LogoNode => localization.Get("Gallery_ObjectLogo", "Logo"),
            ContainerNode when isLogoGroup => localization.Get("Gallery_ObjectLogo", "Logo"),
            ContainerNode => localization.Get("Gallery_ObjectContainer", "Container"),
            TextNode => localization.Get("Gallery_ObjectText", "Text"),
            _ => null,
        };
    }

    /// <summary>
    /// Rows of camera and lens names read as "Model", rows of exposure and date as "Settings";
    /// otherwise the rows' names.
    /// </summary>
    internal static string Composite(IEnumerable<DesignNode?> rows, IEnumerable<string> rowNames,
        ILocalizationService localization)
    {
        var nodes = rows.ToArray();
        if (nodes.All(node => node is TextNode))
        {
            var kinds = nodes.Cast<TextNode>().SelectMany(text => text.Content.Segments.OfType<MetadataBinding>())
                .Select(binding => binding.Field.Split('.')[0]).Distinct().ToArray();
            if (kinds.Length != 0 && kinds.All(kind => kind is "camera" or "lens"))
            {
                return localization.Get("Gallery_FieldFamily_gear", "Model");
            }

            if (kinds.Length != 0 && kinds.All(kind => kind is "exposure" or "capture"))
            {
                return localization.Get("Gallery_FieldFamily_shot", "Settings");
            }
        }

        return string.Join(" · ", rowNames.Distinct());
    }

    /// <summary>
    /// One field names the card after itself ("Lens model"); several fields of one kind take the
    /// kind's name ("Exposure"); a mix lists the first two ("ISO · Date taken").
    /// </summary>
    internal static string? Fields(DesignTextContent content, ILocalizationService localization)
    {
        var fields = content.Segments.OfType<MetadataBinding>().Select(GalleryTextFieldCatalog.SelectionField)
            .Distinct().ToArray();
        if (fields.Length == 0)
        {
            return null;
        }

        string Label(string field) => MetadataLabel(field, localization);
        if (fields.Length == 1)
        {
            return Label(fields[0]);
        }

        var kinds = fields.Select(field => field.Split('.')[0]).Distinct().ToArray();
        if (kinds.Length == 1)
        {
            return localization.Get("Gallery_FieldKind_" + kinds[0], string.Join(" · ", fields.Take(2).Select(Label)));
        }

        return string.Join(" · ", fields.Take(2).Select(Label)) + (fields.Length > 2 ? " …" : "");
    }

    internal static string MetadataLabel(string field, ILocalizationService localization) =>
        localization.Get("Gallery_Metadata_" + field.Replace('.', '_'),
            CamelWords().Replace(field.Replace('.', ' '), "$1 $2"));

    [GeneratedRegex("([a-z])([A-Z])")]
    private static partial Regex CamelWords();
}
