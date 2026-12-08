using Avalonia;
using Avalonia.Data;
using Parergon.App.Views.Controls;
using Xunit;

namespace Parergon.TemplateContractTests;

public sealed class SliderValueEditorTests
{
    [Theory]
    [InlineData("37.9", 0d, 100d, 37d)]
    [InlineData("-37.9", -100d, 100d, -37d)]
    [InlineData("1000", 0d, 100d, 100d)]
    [InlineData("-5", 0d, 100d, 0d)]
    [InlineData("1.9", 1.2d, 9.8d, 2d)]
    [InlineData("9.9", 1.2d, 9.8d, 9d)]
    [InlineData("-.9", -100d, 100d, 0d)]
    [InlineData("+25.9", 0d, 100d, 25d)]
    public void Submission_truncates_toward_zero_and_clamps_to_whole_values_inside_the_slider_range(
        string text, double minimum, double maximum, double expected)
    {
        Assert.True(SliderValueInput.TryNormalize(text, minimum, maximum, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("+")]
    [InlineData(".")]
    [InlineData("12%")]
    [InlineData("14 pt")]
    [InlineData("abc")]
    [InlineData("1e2")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("2,5")]
    [InlineData("10 20")]
    public void Incomplete_input_letters_units_and_non_numeric_values_cannot_be_submitted(string? text)
    {
        Assert.False(SliderValueInput.TryNormalize(text, 0d, 100d, out _));
    }

    [Theory]
    [InlineData(double.NaN, 100d)]
    [InlineData(0d, double.NaN)]
    [InlineData(double.NegativeInfinity, 100d)]
    [InlineData(0d, double.PositiveInfinity)]
    [InlineData(5d, 1d)]
    [InlineData(0.2d, 0.8d)]
    public void Invalid_ranges_or_ranges_without_whole_values_do_not_produce_a_commit(double minimum, double maximum)
    {
        Assert.False(SliderValueInput.TryNormalize("10", minimum, maximum, out _));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("-", true)]
    [InlineData("+.", true)]
    [InlineData("12.5", true)]
    [InlineData("1.2.3", false)]
    [InlineData("5%", false)]
    [InlineData("5pt", false)]
    [InlineData("5 ", false)]
    [InlineData("5-", false)]
    [InlineData("１２", false)]
    public void Numeric_drafts_allow_incomplete_typing_but_reject_letters_units_and_extra_separators(
        string text, bool expected)
    {
        Assert.Equal(expected, SliderValueInput.IsNumericDraft(text));
    }

    [Fact]
    public Task Commit_updates_the_two_way_value_before_the_immediate_commit_event() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var model  = new NumericValue { Value            = 42.75d };
            var editor = new SliderValueEditor { DisplayText = "42.75%", Minimum = 0d, Maximum = 100d, };
            using var binding = editor.Bind(SliderValueEditor.ValueProperty,
                new Binding(nameof(NumericValue.Value)) { Source = model, Mode = BindingMode.TwoWay, });
            var commits = 0;
            editor.ValueCommitted += (_, _) =>
            {
                commits++;
                Assert.Equal(17d, model.Value);
            };

            Assert.True(editor.BeginEdit());
            Assert.Equal("42.75", editor.DraftText);
            editor.DraftText = "17.9";
            Assert.True(editor.CommitEdit());

            Assert.Equal(17d, editor.Value);
            Assert.Equal(17d, model.Value);
            Assert.False(editor.IsEditing);
            Assert.Equal(1, commits);
            Assert.False(editor.CommitEdit());
            Assert.Equal(1, commits);
        });

    [Fact]
    public Task Cancel_preserves_the_latest_slider_value_without_submitting_a_draft() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var editor  = new SliderValueEditor { Value = 42d };
            var commits = 0;
            editor.ValueCommitted += (_, _) => commits++;
            Assert.True(editor.BeginEdit());
            editor.DraftText = "17.9";
            editor.Value     = 23d;
            editor.CancelEdit();

            Assert.Equal(23d, editor.Value);
            Assert.Equal("23", editor.DraftText);
            Assert.False(editor.IsEditing);
            Assert.Equal(0, commits);
        });

    [Fact]
    public Task Invalid_paste_restores_the_current_edit_session_and_incomplete_commit_keeps_the_original_value() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var editor = new SliderValueEditor { Value = 42d };
            Assert.True(editor.BeginEdit());
            editor.DraftText = "17";
            editor.CancelEdit();
            Assert.True(editor.BeginEdit());
            editor.DraftText = "15%";
            Assert.Equal("42", editor.DraftText);
            editor.DraftText = ".";
            Assert.False(editor.CommitEdit());

            Assert.Equal(42d, editor.Value);
            Assert.False(editor.IsEditing);
        });

    [Fact]
    public Task Read_only_or_disabled_editors_do_not_accept_input_and_cancel_when_editability_changes() =>
        AvaloniaTestRuntime.RunAsync(() =>
        {
            var editor = new SliderValueEditor { Value = 42d, IsReadOnly = true };
            Assert.False(editor.BeginEdit());
            editor.IsReadOnly = false;
            editor.IsEnabled  = false;
            Assert.False(editor.BeginEdit());
            editor.IsEnabled = true;
            Assert.True(editor.BeginEdit());
            editor.DraftText  = "17";
            editor.IsReadOnly = true;

            Assert.False(editor.IsEditing);
            Assert.Equal(42d, editor.Value);
            Assert.False(editor.CommitEdit());
        });

    private sealed class NumericValue
    {
        public double Value
        {
            get;
            set;
        }
    }
}
