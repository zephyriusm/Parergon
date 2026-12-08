using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Localization;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.Views.Gallery;
using Xunit;

namespace Parergon.TemplateContractTests;

[Collection(LocalizationTestCollection.Name)]
public sealed class GalleryTextFieldInteractionTests
{
    [Fact]
    public Task Box_field_label_and_arrow_open_one_shared_picker_without_changing_content() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var host = new Host();
            await host.ReadyAsync();
            var opened = 0;
            host.Flyout.Opened += (_, _) => opened++;

            host.Click(host.Box);
            await DrainAsync();
            Assert.True(host.Flyout.IsOpen);
            Assert.Equal(1, opened);
            host.Flyout.Hide();
            await DrainAsync();

            var chip = host.Chips[0];
            var label = chip.GetVisualDescendants().OfType<TextBlock>()
                .Single(text => text.Classes.Contains("gallery-chip-label"));
            var point = host.Center(label);
            host.Press(label, point);
            Assert.Same(chip, host.Pointer.Captured);
            host.Move(chip, point + new Vector(3, 0));
            host.Release(chip, point + new Vector(3, 0));
            await DrainAsync();
            Assert.True(host.Flyout.IsOpen);
            Assert.Equal(2, opened);
            Assert.Null(host.Pointer.Captured);
            host.Flyout.Hide();
            await DrainAsync();

            host.Click(host.Add);
            await DrainAsync();
            Assert.True(host.Flyout.IsOpen);
            Assert.Equal(3, opened);
            Assert.Equal(["camera.model", "lens.model", null], host.Editor.TextChips.Select(item => item.Field));
            Assert.False(host.Editor.IsDirty);
        });

    [Fact]
    public Task Actual_hit_tested_blank_space_and_padding_open_the_field_picker() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var host = new Host();
            await host.ReadyAsync();
            var box         = host.Box;
            var items       = host.View.FindControl<ItemsControl>("GalleryTextChips")!;
            var last        = host.Chips[^1];
            var lastOrigin  = last.TranslatePoint(default, box)!.Value;
            var itemsOrigin = items.TranslatePoint(default, box)!.Value;
            var blankStart  = lastOrigin.X + last.Bounds.Width;
            var blankEnd    = itemsOrigin.X + items.Bounds.Width;
            Assert.True(blankEnd - blankStart > 2, "The fixture needs blank space after its last chip.");
            Point[] points =
            [
                new((blankStart + blankEnd) / 2, lastOrigin.Y + last.Bounds.Height / 2),
                new(box.Bounds.Width / 2, 2),
                new(box.Bounds.Width / 2, box.Bounds.Height - 2),
            ];
            foreach (var point in points)
            {
                var windowPoint = box.TranslatePoint(point, host.Window)!.Value;
                var hit         = host.Hit(windowPoint);
                var chain = string.Join(" > ", hit.GetSelfAndVisualAncestors().OfType<Control>()
                    .Select(control => control.GetType().Name + "#" + control.Name));
                Assert.True(hit.GetSelfAndVisualAncestors().Contains(box), $"Blank point {point} hit {chain}.");
                Assert.DoesNotContain(
                    hit.GetSelfAndVisualAncestors().TakeWhile(visual => !ReferenceEquals(visual, box)),
                    visual => visual is Button or TextBox ||
                              visual is Border border && border.Classes.Contains("gallery-chip"));
                host.ClickAt(windowPoint);
                await DrainAsync();
                Assert.False(host.WindowMoveStarted,
                    $"Blank point {point} hit {chain} and started a window move instead of staying on the field box.");
                Assert.True(host.Flyout.IsOpen, $"Blank point {point} hit {chain}, but the picker stayed closed.");
                Assert.Null(host.Pointer.Captured);
                Assert.False(host.Editor.IsDirty);
                host.Flyout.Hide();
                await DrainAsync();
            }
        });

    [Fact]
    public Task Dragging_reorders_chips_without_opening_the_picker_even_after_returning_to_the_start() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var host       = new Host();
            var       chips      = host.Chips;
            var       first      = (GalleryTextChip)chips[0].DataContext!;
            var       firstPoint = host.Center(chips[0]);
            var       target     = host.Center(chips[1]);
            host.Press(chips[0], firstPoint);
            host.Move(chips[0], target);
            Assert.Equal(0.5, chips[0].Opacity);
            host.Release(chips[0], target);
            await DrainAsync();
            Assert.Same(first, host.Editor.TextChips[1]);
            Assert.False(host.Flyout.IsOpen);
            Assert.Null(host.Pointer.Captured);
            Assert.Equal(1, chips[0].Opacity);

            chips      = host.Chips;
            firstPoint = host.Center(chips[0]);
            host.Press(chips[0], firstPoint);
            host.Move(chips[0], firstPoint + new Vector(12, 0));
            host.Move(chips[0], firstPoint);
            host.Release(chips[0], firstPoint);
            await DrainAsync();
            Assert.False(host.Flyout.IsOpen);
            Assert.Null(host.Pointer.Captured);
        });

    [Fact]
    public Task Remove_buttons_and_custom_text_keep_their_pointer_actions_and_input_focus() =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var host    = new Host();
            var       chip    = host.Chips[0];
            var       removed = (GalleryTextChip)chip.DataContext!;
            var remove = chip.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Classes.Contains("gallery-chip-remove"));
            var icon  = Assert.Single(remove.GetVisualDescendants().OfType<PathIcon>());
            var point = host.Center(icon);
            host.Press(icon, point);
            Assert.NotSame(chip, host.Pointer.Captured);
            Assert.True(remove.IsPressed);
            Assert.False(host.Flyout.IsOpen);
            // Finish the pointer-capture probe outside the button, then use its actual
            // click entry point without relying on a synthetic release's hit-test scene.
            host.Release(remove, default);
            Assert.False(remove.IsPressed);
            new ButtonAutomationPeer(remove).Invoke();
            await DrainAsync();
            Assert.DoesNotContain(removed, host.Editor.TextChips);
            Assert.Equal(2, host.Editor.TextChips.Count);
            Assert.False(host.Flyout.IsOpen);

            var literalChip = host.Chips.Single(item => ((GalleryTextChip)item.DataContext!).IsLiteral);
            var input       = Assert.Single(literalChip.GetVisualDescendants().OfType<TextBox>());
            Assert.True(input.Focus());
            point = host.Center(input);
            host.Press(input, point);
            Assert.NotSame(literalChip, host.Pointer.Captured);
            host.Release(input, point);
            input.SetCurrentValue(TextBox.TextProperty, "Updated caption");
            await DrainAsync();
            Assert.True(input.IsFocused);
            Assert.Equal("Updated caption", host.Editor.TextChips.Single(item => item.IsLiteral).Text);
            Assert.False(host.Flyout.IsOpen);
        });

    [Theory]
    [InlineData(CapabilityMode.Readonly, true)]
    [InlineData(CapabilityMode.Editable, false)]
    public Task Readonly_and_nonleft_clicks_do_not_open_the_picker_or_change_content(CapabilityMode mode,
        bool leftButton) =>
        AvaloniaTestRuntime.RunAsync(async () =>
        {
            using var host = new Host(mode);
            await host.ReadyAsync();
            host.Click(host.Box, leftButton);
            host.Click(host.Chips[0], leftButton);
            await DrainAsync();
            Assert.False(host.Flyout.IsOpen);
            Assert.Null(host.Pointer.Captured);
            Assert.False(host.Editor.IsDirty);
            Assert.Equal(3, host.Editor.TextChips.Count);
        });

    private static async Task DrainAsync() =>
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
        }, DispatcherPriority.Background);

    private sealed class Host : IDisposable
    {
        public Host(CapabilityMode mode = CapabilityMode.Editable)
        {
            var rule = new CapabilityRule
            {
                Target = new TemplateCapabilityTarget(), Property = "text.content", Mode = mode
            };
            Editor = new GalleryFieldEditorViewModel(new(rule.Target, rule), new GalleryValue<DesignTextContent>(new()
                {
                    Segments =
                    [
                        new MetadataBinding { Field = "camera.model" }, new MetadataBinding { Field = "lens.model" },
                        new LiteralSegment { Value  = "Caption" }
                    ],
                    Separator = " | ",
                }), _ => Task.CompletedTask, _ => Task.CompletedTask,
                new LocalizationService("en-US", preferencePath: null));
            View = new GalleryFieldEditorView { DataContext = Editor };
            var root = new Border { Child = View };
            root.PointerPressed += (_, e) =>
            {
                if (e.Handled || !e.GetCurrentPoint(root).Properties.IsLeftButtonPressed)
                {
                    return;
                }

                for (var visual = e.Source as Visual; visual is not null; visual = visual.GetVisualParent())
                {
                    if (visual is Button or TextBox)
                    {
                        return;
                    }
                }

                // MainWindow's root starts OS window dragging on unhandled presses, which swallows PointerReleased.
                WindowMoveStarted = true;
            };
            Window = new Window { Content = root, Width = 420, Height = 260, ShowInTaskbar = false };
            Window.Show();
            Window.UpdateLayout();
        }

        public GalleryFieldEditorViewModel Editor
        {
            get;
        }

        public GalleryFieldEditorView View
        {
            get;
        }

        public Window Window
        {
            get;
        }

        public bool WindowMoveStarted
        {
            get;
            private set;
        }

        public Pointer Pointer
        {
            get;
        } = new(Pointer.GetNextFreeId(), PointerType.Mouse, true);

        public Border Box    => View.FindControl<Border>("GalleryTextChipBox")!;
        public Button Add    => View.FindControl<Button>("GalleryTextChipAdd")!;
        public Flyout Flyout => Assert.IsType<Flyout>(Add.Flyout);

        public Border[] Chips
        {
            get
            {
                Window.UpdateLayout();
                return View.GetVisualDescendants().OfType<Border>()
                    .Where(border => border.Classes.Contains("gallery-chip")).ToArray();
            }
        }

        public Point Center(Control control) =>
            control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), Window)
            ?? throw new InvalidOperationException("The field control is detached.");

        public async Task ReadyAsync()
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
            await DrainAsync();
        }

        public Control Hit(Point point) => Assert.IsAssignableFrom<Control>(Window.InputHitTest(point));

        public void ClickAt(Point point, bool leftButton = true)
        {
            WindowMoveStarted = false;
            Press(Hit(point), point, leftButton);
            if (!WindowMoveStarted)
            {
                Release(Pointer.Captured as Control ?? Hit(point), point, leftButton);
            }
        }

        public void Click(Control source, bool leftButton = true)
        {
            var point = ReferenceEquals(source, Box)
                ? source.TranslatePoint(new Point(8, 2), Window)!.Value
                : Center(source);
            ClickAt(point, leftButton);
        }

        public void Press(Control source, Point point, bool leftButton = true) => source.RaiseEvent(
            new PointerPressedEventArgs(source,
                Pointer, Window, point, 0, new PointerPointProperties(
                    leftButton ? RawInputModifiers.LeftMouseButton : RawInputModifiers.RightMouseButton,
                    leftButton ? PointerUpdateKind.LeftButtonPressed : PointerUpdateKind.RightButtonPressed),
                KeyModifiers.None, 1));

        public void Move(Control source, Point point) => source.RaiseEvent(new PointerEventArgs(
            InputElement.PointerMovedEvent, source,
            Pointer, Window, point, 0,
            new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));

        public void Release(Control source, Point point, bool leftButton = true) => source.RaiseEvent(
            new PointerReleasedEventArgs(source,
                Pointer, Window, point, 0, new PointerPointProperties(RawInputModifiers.None,
                    leftButton ? PointerUpdateKind.LeftButtonReleased : PointerUpdateKind.RightButtonReleased),
                KeyModifiers.None,
                leftButton ? MouseButton.Left : MouseButton.Right));

        public void Dispose()
        {
            Pointer.Capture(null);
            Flyout.Hide();
            View.DataContext = null;
            Window.Close();
        }
    }
}
