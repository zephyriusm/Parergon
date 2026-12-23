using System.Text.RegularExpressions;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Localization;

namespace Parergon.App.ViewModels.Gallery;

/// <summary>Gallery 卡片标题左侧的语义图标类别。</summary>
public enum GalleryCardIconKind
{
    CustomText,
    Gear,
    Exposure,
    Time,
    Location,
    Author,
    General,
    Logo,
    Mixed,
    Anchor,
}

/// <summary>
/// Gallery 卡片与 Studio 大纲的统一语义命名与图标分类器。
/// 仅对 Gallery 暴露的 12 个 EXIF 字段建立「大类 → 子类 → 字段」嵌套分类，并处理纯自定义文字、Logo 与跨大类混用。
/// </summary>
internal static partial class GalleryCardNames
{
    private const int OutlineLiteralMaxLength = 20;

    private enum CardMajorCategory
    {
        Gear,
        Exposure,
        General,
        Logo,
        CustomText,
    }

    internal readonly record struct CardClassification(string? Name, GalleryCardIconKind IconKind);

    internal readonly record struct CompositeEntry(
        DesignNode? Node,
        DesignTextContent? LiveContent,
        bool IsLogoGroup,
        string? ExplicitLabel);

    private readonly record struct SemanticToken(
        string Label,
        GalleryCardIconKind Icon,
        CardMajorCategory? Category,
        string? FieldName = null,
        bool IsEmptyText = false);

    /// <summary>
    /// 按优先级计算卡片名称：作者显式 DisplayName → DisplayGroup → 复合卡片分类 → 单文本（实时或声明）分类 → 对象类型兜底。
    /// 当 <paramref name="includeLiteralHint"/> 为 true 时（用于 Studio 大纲树），未显式命名的纯字面文本会附带简短正文提示。
    /// </summary>
    internal static string? Of(DesignNode? node, string? displayGroup, bool isLogoGroup,
        Func<string>? composite, ILocalizationService localization,
        DesignTextContent? liveContent = null, bool includeLiteralHint = false)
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
            var effective      = liveContent ?? text.Content;
            var classification = ClassifyText(effective, localization);
            if (classification.Name is { Length: > 0 } name)
            {
                return includeLiteralHint && IsPureLiteral(effective)
                    ? FormatLiteralHint(effective, name, localization)
                    : name;
            }
        }

        return FallbackName(node, isLogoGroup, localization);
    }

    /// <summary>计算卡片语义图标（即使作者设置了 DisplayName，图标仍忠实反映卡片当前承载的内容能力）。</summary>
    internal static GalleryCardIconKind IconOf(DesignNode? node, bool isLogoGroup, bool isAnchorCard,
        Func<GalleryCardIconKind>? compositeIcon, ILocalizationService localization,
        DesignTextContent? liveContent = null)
    {
        if (isAnchorCard && node is null)
        {
            return GalleryCardIconKind.Anchor;
        }

        if (compositeIcon is not null)
        {
            return compositeIcon();
        }

        if (node is TextNode text)
        {
            return ClassifyText(liveContent ?? text.Content, localization).IconKind;
        }

        return node switch
        {
            LogoNode => GalleryCardIconKind.Logo,
            ContainerNode when isLogoGroup => GalleryCardIconKind.Logo,
            ContainerNode => GalleryCardIconKind.Mixed,
            _ => isAnchorCard ? GalleryCardIconKind.Anchor : GalleryCardIconKind.Mixed,
        };
    }

    /// <summary>对复合卡片或多子项容器的所有条目做统一语义分类，返回标题与图标。</summary>
    internal static CardClassification ClassifyComposite(IEnumerable<CompositeEntry> entries,
        ILocalizationService localization, TemplateDefinition? definition = null)
    {
        var tokens     = new List<SemanticToken>();
        var seenFields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            CollectEntryTokens(entry, definition, localization, tokens, seenFields);
        }

        return ClassifyTokens(tokens, localization);
    }

    /// <summary>供 Studio 根据静态设计树节点列表计算复合名称的便捷入口。</summary>
    internal static string Composite(IEnumerable<DesignNode?> rows, IEnumerable<string> rowNames,
        ILocalizationService localization, TemplateDefinition? definition = null)
    {
        var entries = rows.Select(node => new CompositeEntry(
            node,
            LiveContent: null,
            IsLogoGroup: node is not null && definition is not null && GalleryLogoGroup.IsGroup(node),
            ExplicitLabel: string.IsNullOrWhiteSpace(node?.DisplayName) ? null : node.DisplayName));
        if (ClassifyComposite(entries, localization, definition).Name is { Length: > 0 } name)
        {
            return name;
        }

        return string.Join(" · ", rowNames.Distinct());
    }

    /// <summary>对单段文本内容执行「字段 → 子类 → 大类 → 2 项直列 / 均匀自定义」分类。</summary>
    internal static CardClassification ClassifyText(DesignTextContent content, ILocalizationService localization)
    {
        var tokens = new List<SemanticToken>();
        var seen   = new HashSet<string>(StringComparer.Ordinal);
        CollectTextTokens(content, explicitLabel: null, localization, tokens, seen);
        return ClassifyTokens(tokens, localization);
    }

    /// <summary>兼容旧调用入口：返回单段文本的分类名称（纯字面文本返回「自定义文字」）。</summary>
    internal static string? Fields(DesignTextContent content, ILocalizationService localization) =>
        ClassifyText(content, localization).Name;

    internal static string MetadataLabel(string field, ILocalizationService localization) =>
        localization.Get("Gallery_Metadata_" + field.Replace('.', '_'),
            CamelWords().Replace(field.Replace('.', ' '), "$1 $2"));

    private static void CollectEntryTokens(CompositeEntry entry, TemplateDefinition? definition,
        ILocalizationService localization, List<SemanticToken> tokens, HashSet<string> seenFields)
    {
        if (entry.Node is TextNode text)
        {
            CollectTextTokens(entry.LiveContent ?? text.Content, entry.ExplicitLabel, localization, tokens, seenFields);
            return;
        }

        if (entry.Node is LogoNode || entry.IsLogoGroup)
        {
            tokens.Add(new SemanticToken(
                entry.ExplicitLabel ?? localization.Get("Gallery_ObjectLogo", "Logo"),
                GalleryCardIconKind.Logo,
                CardMajorCategory.Logo));
            return;
        }

        if (entry.Node is ContainerNode container)
        {
            if (definition is not null && GalleryLogoGroup.IsGroup(container))
            {
                tokens.Add(new SemanticToken(
                    entry.ExplicitLabel ?? localization.Get("Gallery_ObjectLogo", "Logo"),
                    GalleryCardIconKind.Logo,
                    CardMajorCategory.Logo));
                return;
            }

            foreach (var slot in container.Children)
            {
                var child = slot.Node;
                CollectEntryTokens(new CompositeEntry(
                    child,
                    LiveContent: null,
                    IsLogoGroup: definition is not null && GalleryLogoGroup.IsGroup(child),
                    ExplicitLabel: string.IsNullOrWhiteSpace(child.DisplayName) ? null : child.DisplayName),
                    definition, localization, tokens, seenFields);
            }
        }
    }

    private static void CollectTextTokens(DesignTextContent content, string? explicitLabel,
        ILocalizationService localization, List<SemanticToken> tokens, HashSet<string> seenFields)
    {
        var fields = content.Segments.OfType<MetadataBinding>()
            .Select(GalleryTextFieldCatalog.SelectionField)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (fields.Length > 0)
        {
            var useExplicit = fields.Length == 1 && !string.IsNullOrWhiteSpace(explicitLabel);
            foreach (var field in fields)
            {
                if (!seenFields.Add(field))
                {
                    continue;
                }

                tokens.Add(new SemanticToken(
                    useExplicit ? explicitLabel! : MetadataLabel(field, localization),
                    IconOfField(field),
                    ExposedMajorCategoryOf(field),
                    FieldName: field));
            }

            return;
        }

        if (HasVisibleLiteral(content))
        {
            tokens.Add(new SemanticToken(
                !string.IsNullOrWhiteSpace(explicitLabel) ? explicitLabel : CustomTextLabel(localization),
                GalleryCardIconKind.CustomText,
                CardMajorCategory.CustomText));
            return;
        }

        tokens.Add(new SemanticToken(
            !string.IsNullOrWhiteSpace(explicitLabel) ? explicitLabel : EmptyTextLabel(localization),
            GalleryCardIconKind.CustomText,
            Category: null,
            IsEmptyText: true));
    }

    private static CardClassification ClassifyTokens(IReadOnlyList<SemanticToken> tokens,
        ILocalizationService localization)
    {
        if (tokens.Count == 0)
        {
            return new CardClassification(null, GalleryCardIconKind.Mixed);
        }

        if (tokens.Count == 1)
        {
            return new CardClassification(tokens[0].Label, tokens[0].Icon);
        }

        if (tokens.All(token => token.IsEmptyText))
        {
            return new CardClassification(EmptyTextLabel(localization), GalleryCardIconKind.CustomText);
        }

        // 1) 同大类内嵌套匹配：窄规则优先，再升格至大类。
        if (tokens[0].Category is { } singleCategory && tokens.All(token => token.Category == singleCategory))
        {
            return ClassifyWithinMajorCategory(singleCategory, tokens, localization);
        }

        // 2) 跨大类混用：统计各暴露大类数量，严格主导（> 50% 且 ≥ 次大类 2 倍）归为主导大类。
        var counts            = new Dictionary<CardMajorCategory, int>();
        var unclassifiedCount = 0;
        foreach (var token in tokens)
        {
            if (token.Category is { } category)
            {
                counts[category] = counts.GetValueOrDefault(category) + 1;
            }
            else
            {
                unclassifiedCount++;
            }
        }

        if (counts.Count > 0)
        {
            var ordered     = counts.OrderByDescending(pair => pair.Value).ToArray();
            var top         = ordered[0];
            var secondCount = Math.Max(ordered.Length > 1 ? ordered[1].Value : 0, unclassifiedCount);
            if (top.Value > tokens.Count / 2.0 && top.Value >= 2 * secondCount)
            {
                return MajorCategoryClassification(top.Key, localization);
            }
        }

        // 3) 均匀混用：选项 B —— 恰好 2 项时直列，≥3 项时归为「自定义」。
        if (tokens.Count == 2)
        {
            var joined = string.Equals(tokens[0].Label, tokens[1].Label, StringComparison.Ordinal)
                ? tokens[0].Label
                : tokens[0].Label + " · " + tokens[1].Label;
            return new CardClassification(joined, GalleryCardIconKind.Mixed);
        }

        return new CardClassification(localization.Get("Gallery_CardCustom", "Custom"), GalleryCardIconKind.Mixed);
    }

    private static CardClassification ClassifyWithinMajorCategory(CardMajorCategory category,
        IReadOnlyList<SemanticToken> tokens, ILocalizationService localization)
    {
        if (category != CardMajorCategory.Gear)
        {
            return MajorCategoryClassification(category, localization);
        }

        var fields = tokens.Select(token => token.FieldName).OfType<string>()
            .Distinct(StringComparer.Ordinal).ToArray();
        if (fields.Length >= 2)
        {
            if (fields.All(field => field is MetadataFieldNames.CameraModel or MetadataFieldNames.LensModel))
            {
                return new CardClassification(
                    localization.Get("Gallery_FieldFamily_gear", "Model"), GalleryCardIconKind.Gear);
            }

            if (fields.All(field => field is MetadataFieldNames.CameraMake or MetadataFieldNames.CameraModel))
            {
                return new CardClassification(
                    localization.Get("Gallery_FieldKind_camera", "Camera"), GalleryCardIconKind.Gear);
            }

            if (fields.All(field => field is MetadataFieldNames.LensMake or MetadataFieldNames.LensModel))
            {
                return new CardClassification(
                    localization.Get("Gallery_FieldKind_lens", "Lens"), GalleryCardIconKind.Gear);
            }
        }

        return MajorCategoryClassification(CardMajorCategory.Gear, localization);
    }

    private static CardClassification MajorCategoryClassification(CardMajorCategory category,
        ILocalizationService localization) => category switch
    {
        CardMajorCategory.Gear => new CardClassification(
            localization.Get("Gallery_FieldCategory_gear", "Gear"), GalleryCardIconKind.Gear),
        CardMajorCategory.Exposure => new CardClassification(
            localization.Get("Gallery_FieldKind_exposure", "Exposure"), GalleryCardIconKind.Exposure),
        CardMajorCategory.General => new CardClassification(
            localization.Get("Gallery_FieldCategory_general", "General"), GalleryCardIconKind.General),
        CardMajorCategory.Logo => new CardClassification(
            localization.Get("Gallery_ObjectLogo", "Logo"), GalleryCardIconKind.Logo),
        CardMajorCategory.CustomText => new CardClassification(
            CustomTextLabel(localization), GalleryCardIconKind.CustomText),
        _ => new CardClassification(
            localization.Get("Gallery_CardCustom", "Custom"), GalleryCardIconKind.Mixed),
    };

    /// <summary>仅对 Gallery 暴露的 12 个 EXIF 字段返回所属大类；未暴露字段返回 null。</summary>
    private static CardMajorCategory? ExposedMajorCategoryOf(string field) => field switch
    {
        MetadataFieldNames.CameraMake
            or MetadataFieldNames.CameraModel
            or MetadataFieldNames.LensMake
            or MetadataFieldNames.LensModel => CardMajorCategory.Gear,

        MetadataFieldNames.ExposureFocalLength
            or MetadataFieldNames.ExposureFocalLength35mm
            or MetadataFieldNames.ExposureAperture
            or MetadataFieldNames.ExposureShutterSpeed
            or MetadataFieldNames.ExposureIso => CardMajorCategory.Exposure,

        MetadataFieldNames.AuthorArtist
            or MetadataFieldNames.CaptureDateTimeOriginal
            or GalleryTextFieldCatalog.GpsCoordinates => CardMajorCategory.General,

        _ => null,
    };

    private static GalleryCardIconKind IconOfField(string field) => field switch
    {
        MetadataFieldNames.CameraMake
            or MetadataFieldNames.CameraModel
            or MetadataFieldNames.LensMake
            or MetadataFieldNames.LensModel => GalleryCardIconKind.Gear,

        MetadataFieldNames.ExposureFocalLength
            or MetadataFieldNames.ExposureFocalLength35mm
            or MetadataFieldNames.ExposureAperture
            or MetadataFieldNames.ExposureShutterSpeed
            or MetadataFieldNames.ExposureIso => GalleryCardIconKind.Exposure,

        MetadataFieldNames.CaptureDateTimeOriginal => GalleryCardIconKind.Time,
        GalleryTextFieldCatalog.GpsCoordinates => GalleryCardIconKind.Location,
        MetadataFieldNames.AuthorArtist => GalleryCardIconKind.Author,

        // 未暴露的历史/手写单字段按命名空间前缀回退对应图标。
        _ when field.StartsWith("exposure.", StringComparison.Ordinal) => GalleryCardIconKind.Exposure,
        _ when field.StartsWith("camera.", StringComparison.Ordinal)
               || field.StartsWith("lens.", StringComparison.Ordinal) => GalleryCardIconKind.Gear,
        _ when field.StartsWith("capture.", StringComparison.Ordinal) => GalleryCardIconKind.Time,
        _ when field.StartsWith("gps.", StringComparison.Ordinal) => GalleryCardIconKind.Location,
        _ when field.StartsWith("author.", StringComparison.Ordinal) => GalleryCardIconKind.Author,
        _ => GalleryCardIconKind.General,
    };

    private static bool IsPureLiteral(DesignTextContent content) =>
        !content.Segments.OfType<MetadataBinding>().Any() && HasVisibleLiteral(content);

    private static bool HasVisibleLiteral(DesignTextContent content) =>
        content.Segments.OfType<LiteralSegment>().Any(segment => !string.IsNullOrWhiteSpace(segment.Value));

    private static string FormatLiteralHint(DesignTextContent content, string baseName,
        ILocalizationService localization)
    {
        var literal = string.Join(" ",
            content.Segments.OfType<LiteralSegment>()
                .Select(segment => segment.Value.ReplaceLineEndings(" ").Trim())
                .Where(value => value.Length != 0));
        if (literal.Length == 0)
        {
            return baseName;
        }

        if (literal.Length > OutlineLiteralMaxLength)
        {
            literal = literal[..OutlineLiteralMaxLength] + "…";
        }

        return string.Format(localization.Culture,
            localization.Get("Studio_OutlineLiteralHint", "{0} ({1})"), baseName, literal);
    }

    private static string? FallbackName(DesignNode? node, bool isLogoGroup, ILocalizationService localization) =>
        node switch
        {
            LogoNode => localization.Get("Gallery_ObjectLogo", "Logo"),
            ContainerNode when isLogoGroup => localization.Get("Gallery_ObjectLogo", "Logo"),
            ContainerNode => localization.Get("Gallery_ObjectContainer", "Container"),
            TextNode => EmptyTextLabel(localization),
            _ => null,
        };

    private static string CustomTextLabel(ILocalizationService localization) =>
        localization.Get("Gallery_TextChipLiteral", "Custom text");

    private static string EmptyTextLabel(ILocalizationService localization) =>
        localization.Get("Gallery_ObjectText", "Text");

    [GeneratedRegex("([a-z])([A-Z])")]
    private static partial Regex CamelWords();
}
