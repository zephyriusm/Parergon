using System.Collections.ObjectModel;
using System.Globalization;
using Parergon.App.Models.Images;
using Parergon.App.Models.Native;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Rendering;
using TemplateModels = Parergon.App.Models.Templates;

namespace Parergon.App.Services.Templates.Documents;

/// <summary>Evaluates captured design intent against one photo and explicit output context.</summary>
public sealed partial class TemplateDefinitionEvaluator
{
    private readonly TemplateDocumentSerializer _serializer;
    private readonly FontRegistry               _fonts;
    private readonly LogoRegistry               _logos;
    private readonly ITextMeasurementService    _measurement;

    public TemplateDefinitionEvaluator(TemplateDocumentSerializer serializer, FontRegistry fonts,
        LogoRegistry logos, ITextMeasurementService measurement)
    {
        _serializer  = serializer ?? throw new ArgumentNullException(nameof(serializer));
        _fonts       = fonts ?? throw new ArgumentNullException(nameof(fonts));
        _logos       = logos ?? throw new ArgumentNullException(nameof(logos));
        _measurement = measurement ?? throw new ArgumentNullException(nameof(measurement));
    }

    public TemplateEvaluationResult Evaluate(TemplateSnapshot snapshot, ImageMetadata metadata,
        ContainerOutputContext output)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(output);
        // Capture and jointly validate the complete document, including inactive declarations and its digest.
        var captured = _serializer.DeserializeSnapshot(_serializer.SerializeSnapshot(snapshot));
        return new Evaluation(this, captured.Definition, metadata, output).Build();
    }

    private sealed partial class Evaluation
    {
        private readonly TemplateDefinitionEvaluator _owner;
        private readonly TemplateDefinition _definition;
        private readonly ImageMetadata _metadata;
        private readonly ContainerOutputContext _output;
        private readonly CultureInfo _culture;
        private readonly IReadOnlyDictionary<string, SharedTextStyle> _styles;
        private readonly Dictionary<string, ContainerLeafPaint> _leaves = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ContainerDecoration> _decorations = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TemplateModels.ArgbColor> _surfaces = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TemplateModels.ArgbColor> _separatorColors = new(StringComparer.Ordinal);
        private readonly Dictionary<string, LayoutSeparatorKind> _separatorKinds = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ContainerTextPaint> _glyphSeparators = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TemplateAutomaticForeground> _automatic = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TemplateAutomaticForeground> _automaticDecorations = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TemplateOccurrence> _occurrences = new(StringComparer.Ordinal);
        private readonly Dictionary<TemplateModels.CanvasSide, TemplateModels.ArgbColor> _frameColors = [];

        public Evaluation(TemplateDefinitionEvaluator owner, TemplateDefinition definition,
            ImageMetadata metadata, ContainerOutputContext output)
        {
            _owner      = owner;
            _definition = definition;
            _metadata   = metadata;
            _output     = output;
            _culture = definition.Formatting.Locale == "invariant"
                ? CultureInfo.InvariantCulture
                : CultureInfo.GetCultureInfo(definition.Formatting.Locale);
            _styles = definition.TextStyles.ToDictionary(style => style.StyleId, StringComparer.Ordinal);
        }

        public TemplateEvaluationResult Build()
        {
            var layoutBars = new List<LayoutInfoBar>();
            var placements = new List<ContainerPlacement>();
            var rootStyle  = RootStyle(_definition.RootTextStyle);
            foreach (var bar in _definition.InfoBars)
            {
                var path            = "$.definition.infoBars[" + bar.Id + "]";
                var infoBarStyle    = Cascade(rootStyle, bar.StyleId, bar.TextStyle);
                var evaluated       = Node(bar.Root, bar.Id, infoBarStyle, path + ".root", space: InitialSpace(bar));
                var appearanceBarId = Key(bar.Id, bar.Id, 'b');
                layoutBars.Add(new LayoutInfoBar(appearanceBarId, (LayoutContainer)evaluated.Node));
                if (evaluated.Participates || bar.EmptyBehavior == EmptyBehavior.Keep)
                {
                    _surfaces.Add(bar.Id, Surface(bar.Background, path + ".background"));
                }

                placements.Add(Placement(bar, appearanceBarId));
            }

            var frame = new ContainerFrame
            {
                Top    = Frame(_definition.Frame.Top, TemplateModels.CanvasSide.Top),
                Right  = Frame(_definition.Frame.Right, TemplateModels.CanvasSide.Right),
                Bottom = Frame(_definition.Frame.Bottom, TemplateModels.CanvasSide.Bottom),
                Left   = Frame(_definition.Frame.Left, TemplateModels.CanvasSide.Left),
            };
            var background = _definition.Background switch
            {
                SolidBackground solid => new NativeBackgroundPlan(NativeBackgroundMode.Solid, 0, 0)
                {
                    SolidColor = Color(solid.Color)
                },
                BlurredPhotoBackground blur =>
                    new NativeBackgroundPlan(NativeBackgroundMode.Image, blur.Blur / 100d, 0),
                _ => throw Failure("$.definition.background", "The background kind is unsupported."),
            };
            var document = new ContainerPaintDocument
            {
                Layout = new ContainerLayoutDocument
                {
                    InfoBars   = layoutBars.AsReadOnly(),
                    Placements = placements.AsReadOnly(),
                    Frame      = frame,
                    Canvas = new ContainerCanvasPolicy
                    {
                        MinimumAspectRatio = _definition.Canvas.MinimumAspectRatio,
                        WidthExpansionSide = _definition.Canvas.WidthExpansionSide == WidthExpansionSide.Left
                            ? TemplateModels.CanvasSide.Left
                            : TemplateModels.CanvasSide.Right,
                    },
                },
                Leaves = ReadOnly(_leaves),
                Decorations = ReadOnly(_decorations),
                SurfaceColors = ReadOnly(_surfaces),
                SeparatorColors = ReadOnly(_separatorColors),
                SeparatorKinds = ReadOnly(_separatorKinds),
                GlyphSeparators = ReadOnly(_glyphSeparators),
                FrameColors = new ReadOnlyDictionary<TemplateModels.CanvasSide, TemplateModels.ArgbColor>(_frameColors),
                CanvasColor = background.SolidColor ?? new TemplateModels.ArgbColor(0, 0, 0, 0),
                Background = background,
                PhotoCornerRadiusDu = _definition.Canvas.PhotoCornerRadius,
            };
            return new(document, ReadOnly(_automatic), ReadOnly(_occurrences))
            {
                AutomaticDecorationStrokes = ReadOnly(_automaticDecorations),
            };
        }

        private ContainerFrameEdge Frame(FrameEdge edge, TemplateModels.CanvasSide side) => edge switch
        {
            NoFrameEdge => ContainerFrameEdge.None,
            InfoBarFrameEdge owner => ContainerFrameEdge.InfoBar(owner.Bar.Id),
            BorderFrameEdge border => Border(border, side),
            _ => throw Failure("$.definition.frame", "The frame edge kind is unsupported."),
        };

        private ContainerFrameEdge Border(BorderFrameEdge border, TemplateModels.CanvasSide side)
        {
            _frameColors.Add(side, Color(border.Color));
            return ContainerFrameEdge.Border(Length(border.Thickness));
        }

        private static IReadOnlyDictionary<string, T> ReadOnly<T>(Dictionary<string, T> values) =>
            new ReadOnlyDictionary<string, T>(values);

        private static string Key(string placement, string id, char kind = 'n') =>
            "p" + placement.Length.ToString(CultureInfo.InvariantCulture) + ":" + placement + kind
            + id.Length.ToString(CultureInfo.InvariantCulture) + ":" + id;

        private static TemplateModels.ArgbColor Color(string value) => TemplateModels.ArgbColor.Parse(value);

        private static ContainerLayoutException Failure(string path, string message, Exception? inner = null) =>
            new(path, message, inner);

        private static TemplateModels.ArgbColor Surface(BackgroundSpec background, string path) =>
            background is SolidBackground solid
                ? Color(solid.Color)
                : throw Failure(path, "A blurred-photo surface is not supported by the current container paint layer.");
    }
}
