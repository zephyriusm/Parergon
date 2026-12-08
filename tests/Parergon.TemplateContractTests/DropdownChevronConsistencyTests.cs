using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Studio;
using Parergon.App.Views.Controls;
using Parergon.App.Views.Gallery;
using Xunit;
using Path = Avalonia.Controls.Shapes.Path;
namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class DropdownChevronConsistencyTests
{
    private const double ExpectedChevronSize         = 16.0;
    private const double ExpectedCenterFromRightEdge = 15.0;

    [Fact]
    public Task All_form_dropdowns_share_identical_lucide_chevron_geometry_and_right_offset() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var comboBox = new ComboBox
            {
                Width               = 160,
                HorizontalAlignment = HorizontalAlignment.Left,
                ItemsSource         = new[] { "Option A", "Option B" },
                SelectedIndex       = 0,
            };
            var fontSizeEditor = new FontSizeEditor
            {
                Width               = 160,
                HorizontalAlignment = HorizontalAlignment.Left,
                Text                = "24",
            };
            var logoSizeEditor = new LogoSizeEditor
            {
                Width               = 160,
                HorizontalAlignment = HorizontalAlignment.Left,
                Text                = "auto",
            };
            IReadOnlyList<StudioPropertyOption> colorModes =
                [new("none", "None"), new("solid", "Colour")];
            var colorModeEditor = new ColorModeEditor
            {
                Width               = 160,
                HorizontalAlignment = HorizontalAlignment.Left,
                Options             = colorModes,
                SelectedOption      = colorModes[0],
            };
            IReadOnlyList<StudioPropertyOption> sizeModes =
                [new("content", "Fit content"), new("fixed", "Fixed"), new("fill", "Fill")];
            var sizeModeEditor = new SizeModeEditor
            {
                Width               = 160,
                HorizontalAlignment = HorizontalAlignment.Left,
                Options             = sizeModes,
                SelectedOption      = sizeModes[0],
            };
            var chipEditor = CreateTextContentChipEditor();
            var logoPicker = CreateGalleryLogoPicker();

            var panel = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    comboBox,
                    fontSizeEditor,
                    logoSizeEditor,
                    colorModeEditor,
                    sizeModeEditor,
                    chipEditor,
                    logoPicker,
                },
            };
            var window = new Window { Width = 320, Height = 460, Content = panel };
            try
            {
                window.Show();
                LayoutWindow(window, 320, 460);

                var expectedGeometry = FindChevronGeometry();

                // 1. ComboBox
                var cbGlyph = comboBox.GetVisualDescendants().OfType<PathIcon>()
                    .Single(icon => icon.Name == "DropDownGlyph");
                var cbRightSlot = cbGlyph.Margin.Left + cbGlyph.Bounds.Width + cbGlyph.Margin.Right;
                Assert.Equal(29.0, cbRightSlot, 0.5);
                AssertChevronGeometry(comboBox, cbGlyph, expectedGeometry);

                // 2. FontSizeEditor (基准)
                var fseGlyph = fontSizeEditor.FindControl<PathIcon>("FontSizeChevronIcon")!;
                AssertChevronGeometry(fontSizeEditor, fseGlyph, expectedGeometry);

                // 3. LogoSizeEditor
                var lseGlyph = logoSizeEditor.FindControl<PathIcon>("LogoSizeChevronIcon")!;
                AssertChevronGeometry(logoSizeEditor, lseGlyph, expectedGeometry);

                // 4. ColorModeEditor (非纯色与纯色态均保持一致)
                var cmeButton = colorModeEditor.FindControl<Button>("ColorModeButton")!;
                var cmeGlyph  = cmeButton.GetVisualDescendants().OfType<PathIcon>().Single();
                Assert.Equal(28.0, cmeButton.Bounds.Width, 0.5);
                AssertChevronGeometry(colorModeEditor, cmeGlyph, expectedGeometry);

                colorModeEditor.SelectedOption = colorModes[1];
                LayoutWindow(window, 320, 460);
                AssertChevronGeometry(colorModeEditor, cmeGlyph, expectedGeometry);

                // 5. SizeModeEditor (非固定态与固定态均保持一致)
                var smeButton = sizeModeEditor.FindControl<Button>("SizeModeButton")!;
                var smeGlyph  = sizeModeEditor.FindControl<PathIcon>("SizeModeChevronIcon")!;
                Assert.Equal(28.0, smeButton.Bounds.Width, 0.5);
                AssertChevronGeometry(sizeModeEditor, smeGlyph, expectedGeometry);

                sizeModeEditor.ValueText      = "180";
                sizeModeEditor.SelectedOption = sizeModes[1];
                LayoutWindow(window, 320, 460);
                AssertChevronGeometry(sizeModeEditor, smeGlyph, expectedGeometry);

                // 6. GalleryTextChipAdd (相对于外层 GalleryTextChipBox 右缘居中距 15px)
                var chipBox   = chipEditor.FindControl<Border>("GalleryTextChipBox")!;
                var chipAdd   = chipEditor.FindControl<Button>("GalleryTextChipAdd")!;
                var chipGlyph = chipAdd.GetVisualDescendants().OfType<PathIcon>().Single();
                Assert.Equal(28.0, chipAdd.Bounds.Width, 0.5);
                AssertChevronGeometry(chipBox, chipGlyph, expectedGeometry);

                // 7. GalleryLogoPickerButton
                var pickerButton = logoPicker.FindControl<Button>("GalleryLogoPickerButton")!;
                var pickerGlyph = pickerButton.GetVisualDescendants().OfType<PathIcon>()
                    .Single(icon => icon.Classes.Contains("gallery-logo-chevron"));
                AssertChevronGeometry(pickerButton, pickerGlyph, expectedGeometry);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task All_form_dropdown_chevrons_match_five_state_foregrounds_in_dark_and_light_themes() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var application = Application.Current!;
            var original    = application.RequestedThemeVariant;
            try
            {
                foreach (var variant in new[] { ThemeVariant.Dark, ThemeVariant.Light })
                {
                    application.RequestedThemeVariant = variant;

                    var comboBox = new ComboBox
                    {
                        Width               = 160,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        ItemsSource         = new[] { "A", "B" },
                        SelectedIndex       = 0,
                    };
                    var fontSizeEditor = new FontSizeEditor { Width = 160, Text = "24" };
                    var logoSizeEditor = new LogoSizeEditor { Width = 160, Text = "auto" };
                    IReadOnlyList<StudioPropertyOption> colorModes =
                        [new("none", "None"), new("solid", "Colour")];
                    var colorModeEditor = new ColorModeEditor
                    {
                        Width          = 160,
                        Options        = colorModes,
                        SelectedOption = colorModes[0],
                    };
                    IReadOnlyList<StudioPropertyOption> sizeModes =
                        [new("content", "Fit content"), new("fixed", "Fixed")];
                    var sizeModeEditor = new SizeModeEditor
                    {
                        Width          = 160,
                        Options        = sizeModes,
                        SelectedOption = sizeModes[0],
                    };
                    var chipEditor = CreateTextContentChipEditor();
                    var logoPicker = CreateGalleryLogoPicker();

                    var panel = new StackPanel
                    {
                        Spacing = 6,
                        Children =
                        {
                            comboBox,
                            fontSizeEditor,
                            logoSizeEditor,
                            colorModeEditor,
                            sizeModeEditor,
                            chipEditor,
                            logoPicker,
                        },
                    };
                    var window = new Window { Width = 320, Height = 460, Content = panel };
                    try
                    {
                        window.Show();
                        LayoutWindow(window, 320, 460);

                        var secondary = FindBrush(application, variant, "Brush.Text.Secondary");
                        var primary   = FindBrush(application, variant, "Brush.Text.Primary");
                        var disabled  = FindBrush(application, variant, "Brush.Text.Disabled");

                        // ComboBox: default / pointerover / pressed / focus / dropdownopen / disabled
                        var cbGlyph = comboBox.GetVisualDescendants().OfType<PathIcon>()
                            .Single(icon => icon.Name == "DropDownGlyph");
                        AssertStateColors(window, comboBox, cbGlyph,
                            [":pointerover", ":pressed", ":focus", ":dropdownopen"],
                            secondary, primary, disabled);

                        // 复合触发按钮与自定义按钮: default / pointerover / pressed / focus / disabled
                        var fseBtn   = fontSizeEditor.FindControl<Button>("FontSizePresetButton")!;
                        var fseGlyph = fontSizeEditor.FindControl<PathIcon>("FontSizeChevronIcon")!;
                        AssertStateColors(window, fseBtn, fseGlyph,
                            [":pointerover", ":pressed", ":focus"],
                            secondary, primary, disabled);

                        var lseBtn   = logoSizeEditor.FindControl<Button>("LogoSizePresetButton")!;
                        var lseGlyph = logoSizeEditor.FindControl<PathIcon>("LogoSizeChevronIcon")!;
                        AssertStateColors(window, lseBtn, lseGlyph,
                            [":pointerover", ":pressed", ":focus"],
                            secondary, primary, disabled);

                        var cmeBtn   = colorModeEditor.FindControl<Button>("ColorModeButton")!;
                        var cmeGlyph = cmeBtn.GetVisualDescendants().OfType<PathIcon>().Single();
                        AssertStateColors(window, cmeBtn, cmeGlyph,
                            [":pointerover", ":pressed", ":focus"],
                            secondary, primary, disabled);

                        var smeBtn   = sizeModeEditor.FindControl<Button>("SizeModeButton")!;
                        var smeGlyph = sizeModeEditor.FindControl<PathIcon>("SizeModeChevronIcon")!;
                        AssertStateColors(window, smeBtn, smeGlyph,
                            [":pointerover", ":pressed", ":focus"],
                            secondary, primary, disabled);

                        var chipBtn   = chipEditor.FindControl<Button>("GalleryTextChipAdd")!;
                        var chipGlyph = chipBtn.GetVisualDescendants().OfType<PathIcon>().Single();
                        AssertStateColors(window, chipBtn, chipGlyph,
                            [":pointerover", ":pressed", ":focus"],
                            secondary, primary, disabled);

                        var pickerBtn = logoPicker.FindControl<Button>("GalleryLogoPickerButton")!;
                        var pickerGlyph = pickerBtn.GetVisualDescendants().OfType<PathIcon>()
                            .Single(icon => icon.Classes.Contains("gallery-logo-chevron"));
                        AssertStateColors(window, pickerBtn, pickerGlyph,
                            [":pointerover", ":pressed", ":focus"],
                            secondary, primary, disabled);
                    }
                    finally
                    {
                        window.Close();
                    }
                }
            }
            finally
            {
                application.RequestedThemeVariant = original;
            }
        });

    [Fact]
    public Task ComboBox_clear_button_and_compact_font_size_editor_keep_expected_layout() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var clearCombo = new ComboBox
            {
                Width               = 160,
                HorizontalAlignment = HorizontalAlignment.Left,
                Classes             = { "ClearButton" },
                ItemsSource         = new[] { "Option A", "Option B" },
                SelectedIndex       = 0,
            };
            var compactFontSize = new FontSizeEditor
            {
                Width               = 76,
                HorizontalAlignment = HorizontalAlignment.Left,
                Text                = "24",
            };
            var window = new Window
            {
                Width   = 260,
                Height  = 160,
                Content = new StackPanel { Spacing = 8, Children = { clearCombo, compactFontSize } },
            };
            try
            {
                window.Show();
                LayoutWindow(window, 260, 160);

                var clearBtn = clearCombo.GetVisualDescendants().OfType<Button>()
                    .Single(button => button.Name == "ClearButton");
                var dropGlyph = clearCombo.GetVisualDescendants().OfType<PathIcon>()
                    .Single(icon => icon.Name == "DropDownGlyph");

                ((IPseudoClasses)clearCombo.Classes).Set(":pointerover", true);
                LayoutWindow(window, 260, 160);

                Assert.True(clearBtn.IsVisible);
                Assert.False(dropGlyph.IsVisible);
                Assert.Equal(20.0, clearBtn.Bounds.Width, 0.5);
                var clearPos = clearBtn.TranslatePoint(default, clearCombo)!.Value;
                Assert.True(clearPos.X >= 0 && clearPos.X + clearBtn.Bounds.Width <= clearCombo.Bounds.Width + 0.5);

                // FontSizeEditor < 84px 时保持既有紧凑几何（16px 按钮与 12x12 图标）
                var compactBtn   = compactFontSize.FindControl<Button>("FontSizePresetButton")!;
                var compactGlyph = compactFontSize.FindControl<PathIcon>("FontSizeChevronIcon")!;
                Assert.Equal(16.0, compactBtn.Bounds.Width, 0.5);
                Assert.Equal(12.0, compactGlyph.Bounds.Width, 0.5);
                Assert.Equal(12.0, compactGlyph.Bounds.Height, 0.5);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task High_dpi_scaling_long_labels_and_48px_numeric_inputs_keep_usability_without_clipping() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            new LocalizationService("zh-CN", preferencePath: null).Initialize();
            IReadOnlyList<StudioPropertyOption> widthOptions =
            [
                new(StudioObjectPanelViewModel.Content, "随内容"),
                new(StudioObjectPanelViewModel.Fixed, "固定"),
                new(StudioObjectPanelViewModel.Fill, "填满"),
            ];
            IReadOnlyList<StudioPropertyOption> englishWidthOptions =
            [
                new(StudioObjectPanelViewModel.Content, "Fit content"),
                new(StudioObjectPanelViewModel.Fixed, "Fixed"),
                new(StudioObjectPanelViewModel.Fill, "Fill"),
            ];
            var longOption = new StudioPropertyOption("custom", "Defined in the template file (very long label)");

            var longCombo = new ComboBox
            {
                Width        = 129.5,
                ItemsSource  = new[] { longOption },
                SelectedItem = longOption,
                ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<StudioPropertyOption>(
                    (item, _) => new TextBlock
                    {
                        Text         = item?.Label ?? "",
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    }),
            };

            // 模拟 Studio 「更多」半栏 (129.5px) 中 48px 数值框 + 左侧模式 ComboBox
            var modeComboZh = new ComboBox
            {
                ItemsSource         = widthOptions,
                SelectedIndex       = 1,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<StudioPropertyOption>(
                    (item, _) => new TextBlock
                    {
                        Text         = item?.Label ?? "",
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    }),
            };
            var numBoxZh = new TextBox
            {
                Width    = 48,
                MinWidth = 0,
                Padding  = new Thickness(6, 0),
                Margin   = new Thickness(6, 0, 0, 0),
                Text     = "1000",
            };
            var rowZh = new Grid { Width = 129.5, ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            Grid.SetColumn(numBoxZh, 1);
            rowZh.Children.Add(modeComboZh);
            rowZh.Children.Add(numBoxZh);

            var modeComboEn = new ComboBox
            {
                ItemsSource         = englishWidthOptions,
                SelectedIndex       = 1,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<StudioPropertyOption>(
                    (item, _) => new TextBlock
                    {
                        Text         = item?.Label ?? "",
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    }),
            };
            var numBoxEn = new TextBox
            {
                Width    = 48,
                MinWidth = 0,
                Padding  = new Thickness(6, 0),
                Margin   = new Thickness(6, 0, 0, 0),
                Text     = "120.5",
            };
            var rowEn = new Grid { Width = 129.5, ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            Grid.SetColumn(numBoxEn, 1);
            rowEn.Children.Add(modeComboEn);
            rowEn.Children.Add(numBoxEn);

            var fontSizeEditor = new FontSizeEditor { Width = 129.5, Text = "24" };
            var customOption   = new StudioPropertyOption("custom", "在模板文件中定义");
            IReadOnlyList<StudioPropertyOption> customWidthOptions = [.. widthOptions, customOption];
            var sizeFixedZh = new SizeModeEditor
            {
                Width          = 129.5,
                Options        = widthOptions,
                SelectedOption = widthOptions[1],
                ValueText      = "1000",
            };
            var sizeLong = new SizeModeEditor
            {
                Width          = 129.5,
                Options        = customWidthOptions,
                SelectedOption = customOption,
            };
            var scaleHost = new LayoutTransformControl
            {
                Child = new StackPanel
                {
                    Spacing  = 8,
                    Children = { longCombo, fontSizeEditor, rowZh, rowEn, sizeFixedZh, sizeLong },
                },
            };
            var window = new Window { Width = 420, Height = 560, Content = scaleHost };
            try
            {
                window.Show();
                foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
                {
                    scaleHost.LayoutTransform = new ScaleTransform(scale, scale);
                    LayoutWindow(window, 420, 560);

                    // 1. 不同 DPI 缩放倍率下逻辑布局几何和对齐不变
                    var expectedGeometry = FindChevronGeometry();
                    var longGlyph = longCombo.GetVisualDescendants().OfType<PathIcon>()
                        .Single(icon => icon.Name == "DropDownGlyph");
                    var fseGlyph = fontSizeEditor.FindControl<PathIcon>("FontSizeChevronIcon")!;
                    var smeFixedGlyph = sizeFixedZh.FindControl<PathIcon>("SizeModeChevronIcon")!;
                    var smeLongGlyph  = sizeLong.FindControl<PathIcon>("SizeModeChevronIcon")!;
                    AssertChevronGeometry(longCombo, longGlyph, expectedGeometry);
                    AssertChevronGeometry(fontSizeEditor, fseGlyph, expectedGeometry);
                    AssertChevronGeometry(sizeFixedZh, smeFixedGlyph, expectedGeometry);
                    AssertChevronGeometry(sizeLong, smeLongGlyph, expectedGeometry);

                    // 2. 长文案被约束在左侧内容区，不越过或遮挡 DropDownGlyph / SizeModeButton
                    var longPresenter = longCombo.GetVisualDescendants().OfType<ContentPresenter>()
                        .First(presenter => presenter.Name == "ContentPresenter");
                    var glyphOriginX     = longGlyph.TranslatePoint(default, longCombo)!.Value.X;
                    var presenterOriginX = longPresenter.TranslatePoint(default, longCombo)!.Value.X;
                    Assert.True(presenterOriginX + longPresenter.Bounds.Width <= glyphOriginX + 0.5,
                        $"At scale {scale}, ComboBox content ({presenterOriginX + longPresenter.Bounds.Width}) overlapped DropDownGlyph ({glyphOriginX}).");

                    var sizeLongLabel = sizeLong.FindControl<TextBlock>("SizeModeLabel")!;
                    var sizeLongBtn   = sizeLong.FindControl<Button>("SizeModeButton")!;
                    var sizeBtnOriginX   = sizeLongBtn.TranslatePoint(default, sizeLong)!.Value.X;
                    var sizeLabelOriginX = sizeLongLabel.TranslatePoint(default, sizeLong)!.Value.X;
                    Assert.True(sizeLabelOriginX + sizeLongLabel.Bounds.Width <= sizeBtnOriginX + 0.5,
                        $"At scale {scale}, SizeModeLabel ({sizeLabelOriginX + sizeLongLabel.Bounds.Width}) overlapped SizeModeButton ({sizeBtnOriginX}).");

                    // 3. 48px 数值框与半栏 129.5px SizeModeEditor 固定态完整显示 "1000" / "120.5"；"固定" / "Fixed" 无截断
                    AssertTextFitsInside(numBoxZh, $"scale={scale}, text=1000");
                    AssertTextFitsInside(numBoxEn, $"scale={scale}, text=120.5");
                    AssertTextFitsInside(sizeFixedZh.ValueInput, $"scale={scale}, SizeModeEditor=1000");
                    AssertSelectedTextFitsComboBox(modeComboZh, $"scale={scale}, label=固定");
                    AssertSelectedTextFitsComboBox(modeComboEn, $"scale={scale}, label=Fixed");
                }
            }
            finally
            {
                window.Close();
            }
        });

    private static void AssertChevronGeometry(Control host, PathIcon icon, Geometry expectedGeometry)
    {
        var viewbox = icon.GetVisualDescendants().OfType<Viewbox>().Single();
        var path    = icon.GetVisualDescendants().OfType<Path>().Single();

        Assert.Equal(ExpectedChevronSize, viewbox.Bounds.Width, 0.5);
        Assert.Equal(ExpectedChevronSize, viewbox.Bounds.Height, 0.5);
        Assert.Same(expectedGeometry, icon.Data);
        Assert.Null(path.Fill);
        Assert.NotNull(path.Stroke);
        Assert.Equal(2.0, path.StrokeThickness, 0.1);

        var origin         = viewbox.TranslatePoint(default, host)!.Value;
        var centerFromRight = host.Bounds.Width - (origin.X + viewbox.Bounds.Width / 2.0);
        Assert.Equal(ExpectedCenterFromRightEdge, centerFromRight, 0.5);
    }

    private static void AssertStateColors(
        Window window,
        Control target,
        PathIcon icon,
        string[] activePseudoClasses,
        ISolidColorBrush expectedDefault,
        ISolidColorBrush expectedActive,
        ISolidColorBrush expectedDisabled)
    {
        var path = icon.GetVisualDescendants().OfType<Path>().Single();
        LayoutWindow(window, window.Width, window.Height);
        AssertBrushMatch(expectedDefault, path.Stroke, $"{target.GetType().Name} default");

        var pseudo = (IPseudoClasses)target.Classes;
        foreach (var state in activePseudoClasses)
        {
            pseudo.Set(state, true);
            LayoutWindow(window, window.Width, window.Height);
            AssertBrushMatch(expectedActive, path.Stroke, $"{target.GetType().Name} {state}");
            pseudo.Set(state, false);
        }

        target.IsEnabled = false;
        LayoutWindow(window, window.Width, window.Height);
        AssertBrushMatch(expectedDisabled, path.Stroke, $"{target.GetType().Name} :disabled");
        target.IsEnabled = true;
        LayoutWindow(window, window.Width, window.Height);
    }

    private static void AssertBrushMatch(ISolidColorBrush expected, IBrush? actual, string context)
    {
        var solid = Assert.IsAssignableFrom<ISolidColorBrush>(actual);
        Assert.Equal(expected.Color, solid.Color);
        Assert.Equal(expected.Opacity, solid.Opacity, 0.02);
        _ = context;
    }

    private static ISolidColorBrush FindBrush(Application application, ThemeVariant variant, string key)
    {
        Assert.True(application.TryFindResource(key, variant, out var resource),
            $"Resource {key} missing for {variant}.");
        return Assert.IsAssignableFrom<ISolidColorBrush>(resource);
    }

    private static Geometry FindChevronGeometry()
    {
        var application = Application.Current!;
        Assert.True(application.TryFindResource("Geometry.ChevronDown", application.ActualThemeVariant, out var resource),
            "Resource Geometry.ChevronDown missing.");
        return Assert.IsAssignableFrom<Geometry>(resource);
    }

    private static void AssertTextFitsInside(TextBox textBox, string context)
    {
        var presenter = textBox.GetVisualDescendants().OfType<TextPresenter>().First();
        var viewport  = presenter.GetVisualAncestors().OfType<ScrollContentPresenter>().First();
        Assert.True(presenter.Bounds.Width <= viewport.Bounds.Width + 0.5,
            $"{context}: text width {presenter.Bounds.Width} exceeded viewport {viewport.Bounds.Width}.");
    }

    private static void AssertSelectedTextFitsComboBox(ComboBox comboBox, string context)
    {
        var presenter = comboBox.GetVisualDescendants().OfType<ContentPresenter>()
            .First(item => item.Name == "ContentPresenter");
        var textBlock = presenter.GetVisualDescendants().OfType<TextBlock>().Single();
        // Measure without truncation constraint to compare desired single-line width vs slot width
        textBlock.Measure(new Size(double.PositiveInfinity, comboBox.Bounds.Height));
        Assert.True(textBlock.DesiredSize.Width <= presenter.Bounds.Width + 0.5,
            $"{context}: desired label width {textBlock.DesiredSize.Width} exceeded presenter width {presenter.Bounds.Width}.");
    }

    private static GalleryFieldEditorView CreateTextContentChipEditor()
    {
        var rule = new CapabilityRule
        {
            Target   = new TemplateCapabilityTarget(),
            Property = "text.content",
            Mode     = CapabilityMode.Editable,
        };
        var field = new GalleryEditableField(rule.Target, rule);
        var model = new GalleryFieldEditorViewModel(
            field,
            new GalleryValue<DesignTextContent>(new DesignTextContent
            {
                Segments = [new LiteralSegment { Value = "Sample" }],
            }),
            _ => Task.CompletedTask,
            _ => Task.CompletedTask,
            new LocalizationService("zh-CN", preferencePath: null));
        return new GalleryFieldEditorView
        {
            DataContext         = model,
            Width               = 160,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
    }

    private static GalleryFieldEditorView CreateGalleryLogoPicker()
    {
        var logos = new Parergon.App.Services.Logos.LogoRegistry();
        var rule = new CapabilityRule
        {
            Target   = new TemplateCapabilityTarget(),
            Property = "graphic.source",
            Mode     = CapabilityMode.Editable,
        };
        var field = new GalleryEditableField(rule.Target, rule);
        var model = new GalleryFieldEditorViewModel(
            field,
            new GalleryValue<LogoSourceSpec>(new AutoLogoSource()),
            _ => Task.CompletedTask,
            _ => Task.CompletedTask,
            new LocalizationService("zh-CN", preferencePath: null),
            logos: logos);
        return new GalleryFieldEditorView
        {
            DataContext         = model,
            Width               = 160,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
    }

    private static void LayoutWindow(Window window, double width, double height)
    {
        window.Measure(new Size(width, height));
        window.Arrange(new Rect(0, 0, width, height));
        window.UpdateLayout();
    }
}
