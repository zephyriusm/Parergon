using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Parergon.App.Models.Images;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.Views.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryPhotoPanelTests
{
    [Theory]
    [InlineData("zh-CN", 200)]
    [InlineData("zh-CN", 240)]
    [InlineData("zh-CN", 280)]
    [InlineData("en-US", 280)]
    public Task Photo_actions_fit_the_narrow_sidebar_and_keyboard_selection_removal_returns_to_the_empty_state(
        string culture, int sidebarWidth) => AvaloniaTestRuntime.RunAsync(async () =>
    {
        using var fixture = new GalleryWorkspaceLayoutTests.Fixture(culture, 980, 620,
            ReviewDirectory());
        var view = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
        var grid = view.FindControl<Grid>("GalleryWorkspaceGrid")!;
        grid.ColumnDefinitions[0].Width = new GridLength(sidebarWidth);
        var selectAll        = view.FindControl<Button>("GallerySelectAllButton")!;
        var count            = view.FindControl<TextBlock>("GallerySelectionCount")!;
        var remove           = view.FindControl<Button>("GalleryRemoveSelectedButton")!;
        var session          = fixture.Workspace.Gallery.Session;
        var selectAllLabel   = culture == "zh-CN" ? "全选" : "Select All";
        var deselectAllLabel = culture == "zh-CN" ? "取消全选" : "Deselect All";
        fixture.Arrange();
        Assert.False(selectAll.IsEffectivelyEnabled);
        Assert.False(remove.IsEffectivelyEnabled);

        await fixture.PreparePhotoAsync();
        fixture.Window.ShowInTaskbar = false;
        fixture.Window.Show();
        var first = Assert.Single(session.Images);
        session.Images.Add(new ImageItemViewModel(new ImageProbe(first.Identity + "|photo-panel-test", first.Version,
                first.SourcePath, first.Format, first.EncodedPixelSize, first.NormalizedPixelSize, first.Orientation),
            100));
        fixture.Arrange();
        Assert.Equal(selectAllLabel, selectAll.Content);
        Assert.True(remove.IsEffectivelyEnabled);
        AssertFooterLayout(view, selectAll, count, remove, "1 / 2");
        fixture.Capture($"photo-panel-partial-{sidebarWidth}");

        PressSpace(selectAll);
        fixture.Arrange();
        Assert.Equal(2, session.SelectedImageCount);
        Assert.Equal(deselectAllLabel, selectAll.Content);
        AssertFooterLayout(view, selectAll, count, remove, "2 / 2");

        PressSpace(selectAll);
        fixture.Arrange();
        Assert.Equal(0, session.SelectedImageCount);
        Assert.Equal(selectAllLabel, selectAll.Content);
        Assert.False(remove.IsEffectivelyEnabled);
        AssertFooterLayout(view, selectAll, count, remove, "0 / 2");

        PressSpace(selectAll);
        Assert.Equal(2, session.SelectedImageCount);
        PressSpace(remove);
        fixture.Arrange();
        Assert.Empty(session.Images);
        Assert.Null(session.SelectedImage);
        Assert.True(File.Exists(fixture.Sample.FilePath));
        Assert.Equal(selectAllLabel, selectAll.Content);
        Assert.False(selectAll.IsEffectivelyEnabled);
        Assert.False(remove.IsEffectivelyEnabled);
        Assert.True(view.FindControl<Button>("GalleryPhotoDropZone")!.IsVisible);
        Assert.True(view.FindControl<Button>("GalleryEmptyImportButton")!.IsVisible);
        AssertFooterLayout(view, selectAll, count, remove, "0 / 0");
    });

    [Fact]
    public Task Filmstrip_keeps_two_column_3_to_2_uniform_thumbnails_across_sidebar_widths_and_splitter_double_click_resets() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture("zh-CN", 1280, 780, ReviewDirectory());
            var view    = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var grid    = view.FindControl<Grid>("GalleryWorkspaceGrid")!;
            var list    = view.FindControl<ListBox>("FilmstripList")!;
            var session = fixture.Workspace.Gallery.Session;

            await fixture.PreparePhotoAsync();
            fixture.Window.ShowInTaskbar = false;
            fixture.Window.Show();
            var first = Assert.Single(session.Images);
            for (var index = 1; index < 4; index++)
            {
                session.Images.Add(new ImageItemViewModel(new ImageProbe(
                    first.Identity + $"|ratio-test-{index}", first.Version, first.SourcePath, first.Format,
                    first.EncodedPixelSize, first.NormalizedPixelSize, first.Orientation), 100));
            }

            foreach (var sidebarWidth in new[] { 200d, 280d, 380d })
            {
                grid.ColumnDefinitions[0].Width = new GridLength(sidebarWidth, GridUnitType.Pixel);
                fixture.Arrange();

                var uniformGrid = Assert.Single(list.GetVisualDescendants().OfType<UniformGrid>());
                Assert.Equal(2, uniformGrid.Columns);

                var thumbnails = list.GetVisualDescendants().OfType<Border>()
                    .Where(border => border.Classes.Contains("filmstrip-thumbnail"))
                    .ToList();
                Assert.Equal(4, thumbnails.Count);

                foreach (var thumb in thumbnails)
                {
                    Assert.True(thumb.Bounds.Width > 60d);
                    Assert.Equal(1.5d, thumb.Bounds.Width / thumb.Bounds.Height, 0.03d);
                    var preview = Assert.Single(thumb.GetVisualDescendants().OfType<FilmstripThumbnailControl>());
                    Assert.False(preview.IsCropMode);
                }

                // 验证双列并排：第一行第二张卡片在第一张右侧，第三张在第一张下方。
                var firstRect  = BoundsIn(thumbnails[0], list);
                var secondRect = BoundsIn(thumbnails[1], list);
                var thirdRect  = BoundsIn(thumbnails[2], list);
                Assert.True(secondRect.Left > firstRect.Right);
                Assert.Equal(firstRect.Top, secondRect.Top, 1d);
                Assert.True(thirdRect.Top > firstRect.Bottom);
            }

            // 拖动后双击左右分隔条应分别复位到默认宽度 280px / 300px。
            var leftSplitter  = view.FindControl<GridSplitter>("GalleryLeftSplitter")!;
            var rightSplitter = view.FindControl<GridSplitter>("GalleryRightSplitter")!;
            grid.ColumnDefinitions[0].Width = new GridLength(360d, GridUnitType.Pixel);
            grid.ColumnDefinitions[4].Width = new GridLength(380d, GridUnitType.Pixel);
            fixture.Arrange();

            var singlePress = Press(leftSplitter, 1);
            leftSplitter.RaiseEvent(singlePress);
            // 单击应交由 GridSplitter 自身处理拖拽，不触发双击复位。
            Assert.Equal(360d, grid.ColumnDefinitions[0].ActualWidth, 1d);

            var rightClickDouble = Press(leftSplitter, 2, leftButton: false);
            leftSplitter.RaiseEvent(rightClickDouble);
            Assert.Equal(360d, grid.ColumnDefinitions[0].ActualWidth, 1d);

            var leftDouble = Press(leftSplitter, 2);
            leftSplitter.RaiseEvent(leftDouble);
            Assert.True(leftDouble.Handled);
            fixture.Arrange();
            Assert.Equal(280d, grid.ColumnDefinitions[0].ActualWidth, 1d);

            var rightDouble = Press(rightSplitter, 2);
            rightSplitter.RaiseEvent(rightDouble);
            Assert.True(rightDouble.Handled);
            fixture.Arrange();
            Assert.Equal(300d, grid.ColumnDefinitions[4].ActualWidth, 1d);
        });

    private static PointerPressedEventArgs Press(Control source, int clickCount, bool leftButton = true) =>
        new(source, new Pointer(0, PointerType.Mouse, true), source, default, 0,
            new PointerPointProperties(
                leftButton ? RawInputModifiers.LeftMouseButton : RawInputModifiers.RightMouseButton,
                leftButton ? PointerUpdateKind.LeftButtonPressed : PointerUpdateKind.RightButtonPressed),
            KeyModifiers.None, clickCount);

    private static void PressSpace(Button button)
    {
        Assert.True(button.Focus());
        Assert.True(button.IsFocused);
        var down = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space };
        button.RaiseEvent(down);
        Assert.True(down.Handled);
        var up = new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Space };
        button.RaiseEvent(up);
        Assert.True(up.Handled);
    }

    private static string ReviewDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Parergon.slnx")))
            {
                return Path.Combine(directory.FullName, "build", "photo-panel-review-20261117");
            }
        }

        throw new InvalidOperationException("The repository root for photo panel screenshots was not found.");
    }

    private static void AssertFooterLayout(GalleryView view, Button selectAll, TextBlock count, Button remove,
        string countText)
    {
        var footer = Assert.Single(view.GetVisualDescendants().OfType<Border>(),
            border => border.Classes.Contains("photo-panel-footer"));
        Assert.All(new Control[] { selectAll, count, remove }, control => AssertInside(control, footer));
        Assert.True(BoundsIn(selectAll, footer).Right <= BoundsIn(count, footer).Left + 1);
        Assert.True(BoundsIn(count, footer).Right <= BoundsIn(remove, footer).Left + 1);
        AssertTextFits(count, countText);
        foreach (var button in new Button[] { selectAll, remove })
        {
            var label = Assert.Single(button.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == button.Content?.ToString());
            AssertInside(label, button);
            AssertTextFits(label, label.Text!);
        }
    }

    private static void AssertTextFits(TextBlock rendered, string text)
    {
        var natural = new TextBlock
        {
            Text       = text,
            FontFamily = rendered.FontFamily,
            FontSize   = rendered.FontSize,
            FontWeight = rendered.FontWeight,
            FontStyle  = rendered.FontStyle,
        };
        natural.Measure(Size.Infinity);
        Assert.True(natural.DesiredSize.Width <= rendered.Bounds.Width + 1,
            $"'{text}' needs {natural.DesiredSize.Width}px but has {rendered.Bounds.Width}px.");
    }

    private static Rect BoundsIn(Control control, Visual parent) => new(
        control.TranslatePoint(default, parent) ?? throw new InvalidOperationException("The photo action is detached."),
        control.Bounds.Size);

    private static void AssertInside(Control control, Control container)
    {
        var bounds = BoundsIn(control, container);
        Assert.True(bounds.Width > 0 && bounds.Height > 0,
            $"{control.Name ?? control.GetType().Name} has no layout area.");
        Assert.True(bounds.Left >= -1 && bounds.Top >= -1
                                      && bounds.Right <= container.Bounds.Width + 1 &&
                                      bounds.Bottom <= container.Bounds.Height + 1,
            $"{control.Name ?? control.GetType().Name} {bounds} overflows {container.Name ?? container.GetType().Name} {container.Bounds.Size}.");
    }
}
