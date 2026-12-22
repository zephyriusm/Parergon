using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Parergon.App.Models.Templates.Documents;

/// <summary>
/// What Gallery may adjust on a photo, derived from the design itself. A template does not declare this:
/// every text, logo, card container, separator and overlay offers the same fixed set of fields.
/// </summary>
public static class TemplateCapabilityCatalog
{
    /// <summary>Spacing between the rows of a card, in du.</summary>
    public static readonly NumericRange CardGapRange = new() { Min = 0, Max = 40 };

    /// <summary>画布圆角、阴影与外框尺寸的非负 du 范围。</summary>
    public static readonly NumericRange NonnegativeDuRange = new() { Min = 0 };

    /// <summary>
    /// Complete fixed set of capability properties exposed by Gallery (single source of truth).
    /// </summary>
    public static readonly ImmutableArray<string> SupportedProperties =
    [
        "canvas.photoCornerRadius", "canvas.photoShadow",
        "frame.borderThickness",
        "frame.topBarThickness", "frame.rightBarThickness", "frame.bottomBarThickness", "frame.leftBarThickness",
        "text.content", "text.fontSize", "text.align",
        "text.font.familyId", "text.font.weight", "text.font.slant", "text.foreground",
        "graphic.source",
        "stack.direction", "stack.crossAlign", "stack.gap", "stack.separator",
        "placement.anchor",
    ];

    /// <summary>判断属性是否属于 Gallery 顶部“边框与外观”卡片，不归入下方内容对象卡片组。</summary>
    public static bool IsFrameAppearanceProperty(string property) => property is
        "canvas.photoCornerRadius" or "canvas.photoShadow" or "frame.borderThickness" or
        "frame.topBarThickness" or "frame.rightBarThickness" or
        "frame.bottomBarThickness" or "frame.leftBarThickness";

    /// <summary>返回结构边信息栏厚度对应的能力属性名。</summary>
    public static string BarThicknessProperty(FrameSide side) => side switch
    {
        FrameSide.Top => "frame.topBarThickness",
        FrameSide.Right => "frame.rightBarThickness",
        FrameSide.Bottom => "frame.bottomBarThickness",
        FrameSide.Left => "frame.leftBarThickness",
        _ => throw new ArgumentOutOfRangeException(nameof(side)),
    };

    /// <summary>判断模板是否存在至少一条可编辑的绝对长度纯边框边。</summary>
    public static bool HasEditableBorders(TemplateDefinition definition) =>
        EditableBorderThicknesses(definition.Frame).Any();

    /// <summary>获取模板中可编辑绝对长度纯边框的主宽度（取各边框最大值；无边框时为 0）。</summary>
    public static double GetPrimaryBorderThickness(TemplateDefinition definition)
    {
        var values = EditableBorderThicknesses(definition.Frame).ToArray();
        return values.Length == 0 ? 0d : values.Max();
    }

    /// <summary>判断模板四侧是否均无边框/信息栏（如纯叠加模板）。</summary>
    public static bool HasAnyFrameSide(TemplateDefinition definition) =>
        definition.Frame.Top is not NoFrameEdge || definition.Frame.Right is not NoFrameEdge
        || definition.Frame.Bottom is not NoFrameEdge || definition.Frame.Left is not NoFrameEdge;

    /// <summary>检查某条边是否为可在 Gallery 调整厚度的结构信息栏边，并输出当前厚度及是否调节内容下限。</summary>
    public static bool TryGetEditableBarThickness(FrameEdge edge, out double thickness, out bool isContentMin)
    {
        if (edge is InfoBarFrameEdge barEdge)
        {
            switch (barEdge.Bar.Thickness)
            {
                case FixedAxisSize { Value: AbsoluteLength fixedValue }:
                    thickness    = fixedValue.Value;
                    isContentMin = false;
                    return true;
                case ContentAxisSize { Min: AbsoluteLength minValue }:
                    thickness    = minValue.Value;
                    isContentMin = true;
                    return true;
            }
        }

        thickness    = 0d;
        isContentMin = false;
        return false;
    }

    private static IEnumerable<double> EditableBorderThicknesses(DesignFrame frame)
    {
        foreach (var edge in new[] { frame.Top, frame.Right, frame.Bottom, frame.Left })
        {
            if (edge is BorderFrameEdge { Thickness: AbsoluteLength absolute })
            {
                yield return absolute.Value;
            }
        }
    }

    private static readonly ImmutableArray<string> TextProperties =
    [
        "text.content", "text.fontSize", "text.align",
        "text.font.familyId", "text.font.weight", "text.font.slant", "text.foreground",
    ];

    private static readonly ImmutableArray<string> CardLayoutProperties =
    [
        "stack.direction", "stack.crossAlign", "stack.gap",
    ];

    private static readonly ImmutableArray<string> CardTextProperties =
    [
        "text.font.familyId", "text.font.weight", "text.font.slant", "text.foreground",
    ];

    /// <summary>Returns true when the node is a text or recursively contains at least one text descendant.</summary>
    public static bool ContainsText(DesignNode node) =>
        node is TextNode || (node is ContainerNode { Children.IsDefault: false } container &&
                             container.Children.Any(slot => slot?.Node is not null && ContainsText(slot.Node)));

    private static readonly ConditionalWeakTable<TemplateDefinition, TemplateCapabilities> Cache = new();

    public static TemplateCapabilities Derive(TemplateDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return Cache.GetValue(definition, Build);
    }

    private static TemplateCapabilities Build(TemplateDefinition definition)
    {
        var rules          = ImmutableArray.CreateBuilder<CapabilityRule>();
        var templateTarget = new TemplateCapabilityTarget();
        if (HasEditableBorders(definition))
        {
            rules.Add(Rule(templateTarget, "frame.borderThickness"));
        }

        foreach (var (side, edge) in new[]
                 {
                     (FrameSide.Top, definition.Frame.Top),
                     (FrameSide.Right, definition.Frame.Right),
                     (FrameSide.Bottom, definition.Frame.Bottom),
                     (FrameSide.Left, definition.Frame.Left),
                 })
        {
            if (TryGetEditableBarThickness(edge, out _, out _))
            {
                rules.Add(Rule(templateTarget, BarThicknessProperty(side)));
            }
        }

        rules.Add(Rule(templateTarget, "canvas.photoCornerRadius"));
        rules.Add(Rule(templateTarget, "canvas.photoShadow"));

        foreach (var bar in definition.InfoBars)
        {
            if (bar.Root is not null)
            {
                Node(bar.Root, parent: null, rules);
            }

            if (bar is OverlayInfoBar && bar.Id is not null)
            {
                rules.Add(Rule(new InfoBarCapabilityTarget { InfoBarId = bar.Id }, "placement.anchor"));
            }
        }

        return new TemplateCapabilities { Rules = rules.ToImmutable() };
    }

    private static void Node(DesignNode node, ContainerNode? parent, ImmutableArray<CapabilityRule>.Builder rules)
    {
        if (node.NodeId is null)
        {
            return;
        }

        var target = new NodeCapabilityTarget { NodeId = node.NodeId };
        switch (node)
        {
            case TextNode:
                foreach (var property in TextProperties)
                {
                    rules.Add(Rule(target, property));
                }

                break;
            case LogoNode:
                rules.Add(Rule(target, "graphic.source"));
                break;
            case ContainerNode container:
                if (container is { AsCard: true, Layout: StackLayout })
                {
                    foreach (var property in CardLayoutProperties)
                    {
                        rules.Add(Rule(target, property));
                    }

                    if (ContainsText(container))
                    {
                        foreach (var property in CardTextProperties)
                        {
                            rules.Add(Rule(target, property));
                        }
                    }
                }

                // A logo group always offers its separator, so one built without a separator can be given one.
                // A card with a logo gets the same control; Gallery hides it while the card has no spacing
                // and no separator, but keeps it reachable once either exists.
                // A structural (non-card, non-logo-group) container stays invisible to Gallery even when it sets a separator.
                if (IsLogoGroup(container) || IsLogoCard(container) ||
                    container is { AsCard: true, Layout: StackLayout { Separator: not null } })
                {
                    rules.Add(Rule(target, "stack.separator"));
                }

                if (!container.Children.IsDefault)
                {
                    foreach (var slot in container.Children)
                    {
                        if (slot?.Node is not null)
                        {
                            Node(slot.Node, container, rules);
                        }
                    }
                }

                break;
        }
    }

    /// <summary>A horizontal stack of two or more logos and nothing else, edited in Gallery as one logo card.</summary>
    public static bool IsLogoGroup(DesignNode node) => node is ContainerNode
                                                       {
                                                           Layout: StackLayout
                                                           {
                                                               Direction: StackDirection.Horizontal
                                                           }
                                                       } container
                                                       && !container.Children.IsDefault &&
                                                       container.Children.Length >= 2 &&
                                                       container.Children.All(child => child.Node is LogoNode);

    /// <summary>
    /// A horizontal card that contains a logo besides its other objects. Gallery offers its stack separator
    /// so a card built without one can still be given one; the card hides the control while it has no spacing.
    /// </summary>
    public static bool IsLogoCard(DesignNode node) => node is ContainerNode
                                                      {
                                                          AsCard: true,
                                                          Layout: StackLayout
                                                          {
                                                              Direction: StackDirection.Horizontal
                                                          }
                                                      } container
                                                      && !container.Children.IsDefault &&
                                                      container.Children.Length >= 2 &&
                                                      container.Children.Any(child => child.Node is LogoNode);

    private static CapabilityRule Rule(CapabilityTarget target, string property) => property switch
    {
        "stack.gap" => new CapabilityRule
        {
            Target = target, Property = property, Mode = CapabilityMode.Editable, Range = CardGapRange
        },
        "canvas.photoCornerRadius" or "canvas.photoShadow" or "frame.borderThickness"
            or "frame.topBarThickness" or "frame.rightBarThickness"
            or "frame.bottomBarThickness" or "frame.leftBarThickness" => new CapabilityRule
        {
            Target = target, Property = property, Mode = CapabilityMode.Editable, Range = NonnegativeDuRange
        },
        _ => new CapabilityRule { Target = target, Property = property, Mode = CapabilityMode.Editable },
    };
}
