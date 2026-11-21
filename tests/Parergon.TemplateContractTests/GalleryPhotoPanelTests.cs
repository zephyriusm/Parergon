using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Parergon.App.Models.Images;
using Parergon.App.ViewModels;
using Parergon.App.Views;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryPhotoPanelTests
{
    [Theory]
    [InlineData("zh-CN", 200)]
    [InlineData("zh-CN", 240)]
    [InlineData("en-US", 240)]
    public Task Photo_actions_fit_the_narrow_sidebar_and_keyboard_selection_removal_returns_to_the_empty_state(
        string culture, int sidebarWidth) => AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var fixture = new GalleryWorkspaceLayoutTests.Fixture(culture, 980, 620,
                ReviewDirectory());
            var view = fixture.Window.FindControl<GalleryView>("GalleryWorkspaceView")!;
            var grid = view.FindControl<Grid>("GalleryWorkspaceGrid")!;
            grid.ColumnDefinitions[0].Width = new GridLength(sidebarWidth);
            var selectAll = view.FindControl<Button>("GallerySelectAllButton")!;
            var count = view.FindControl<TextBlock>("GallerySelectionCount")!;
            var remove = view.FindControl<Button>("GalleryRemoveSelectedButton")!;
            var session = fixture.Workspace.Gallery.Session;
            var selectAllLabel = culture == "zh-CN" ? "全选" : "Select All";
            var deselectAllLabel = culture == "zh-CN" ? "取消全选" : "Deselect All";
            fixture.Arrange();
            Assert.False(selectAll.IsEffectivelyEnabled);
            Assert.False(remove.IsEffectivelyEnabled);

            await fixture.PreparePhotoAsync();
            fixture.Window.ShowInTaskbar = false;
            fixture.Window.Show();
            var first = Assert.Single(session.Images);
            session.Images.Add(new ImageItemViewModel(new ImageProbe(first.Identity + "|photo-panel-test", first.Version,
                first.SourcePath, first.Format, first.EncodedPixelSize, first.NormalizedPixelSize, first.Orientation), 100));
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
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Parergon.slnx")))
            {
                return Path.Combine(directory.FullName, "build", "photo-panel-review-20261117");
            }
        }
        throw new InvalidOperationException("The repository root for photo panel screenshots was not found.");
    }

    private static void AssertFooterLayout(GalleryView view, Button selectAll, TextBlock count, Button remove, string countText)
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
            Text = text,
            FontFamily = rendered.FontFamily,
            FontSize = rendered.FontSize,
            FontWeight = rendered.FontWeight,
            FontStyle = rendered.FontStyle,
        };
        natural.Measure(Size.Infinity);
        Assert.True(natural.DesiredSize.Width <= rendered.Bounds.Width + 1,
            $"'{text}' needs {natural.DesiredSize.Width}px but has {rendered.Bounds.Width}px.");
    }

    private static Rect BoundsIn(Control control, Visual parent) => new(
        control.TranslatePoint(default, parent) ?? throw new InvalidOperationException("The photo action is detached."), control.Bounds.Size);

    private static void AssertInside(Control control, Control container)
    {
        var bounds = BoundsIn(control, container);
        Assert.True(bounds.Width > 0 && bounds.Height > 0, $"{control.Name ?? control.GetType().Name} has no layout area.");
        Assert.True(bounds.Left >= -1 && bounds.Top >= -1
            && bounds.Right <= container.Bounds.Width + 1 && bounds.Bottom <= container.Bounds.Height + 1,
            $"{control.Name ?? control.GetType().Name} {bounds} overflows {container.Name ?? container.GetType().Name} {container.Bounds.Size}.");
    }
}
