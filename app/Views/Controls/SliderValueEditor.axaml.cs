using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Parergon.App.Views.Controls;

/// <summary>Edits a slider value as a unit-free numeric draft, committing only whole values.</summary>
public partial class SliderValueEditor : UserControl
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<SliderValueEditor, double>(
        nameof(Value), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> MinimumProperty =
        AvaloniaProperty.Register<SliderValueEditor, double>(
            nameof(Minimum));

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<SliderValueEditor, double>(
            nameof(Maximum), 100d);

    public static readonly StyledProperty<string> DisplayTextProperty =
        AvaloniaProperty.Register<SliderValueEditor, string>(
            nameof(DisplayText), string.Empty);

    public static readonly StyledProperty<bool> IsReadOnlyProperty = AvaloniaProperty.Register<SliderValueEditor, bool>(
        nameof(IsReadOnly));

    public static readonly DirectProperty<SliderValueEditor, bool> IsEditingProperty =
        AvaloniaProperty.RegisterDirect<SliderValueEditor, bool>(nameof(IsEditing), editor => editor.IsEditing);

    public static readonly RoutedEvent<RoutedEventArgs> ValueCommittedEvent =
        RoutedEvent.Register<SliderValueEditor, RoutedEventArgs>(
            nameof(ValueCommitted), RoutingStrategies.Bubble);

    private bool   _isEditing;
    private bool   _isUpdatingInput;
    private string _acceptedDraft = string.Empty;

    public SliderValueEditor()
    {
        InitializeComponent();
        ValueInput.AddHandler(TextInputEvent, OnNumericTextInput, RoutingStrategies.Tunnel);
        ValueInput.PropertyChanged += OnInputPropertyChanged;
        PropertyChanged            += OnEditorPropertyChanged;
        DataContextChanged += delegate
        {
            CancelEdit();
        };
    }

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public string DisplayText
    {
        get => GetValue(DisplayTextProperty);
        set => SetValue(DisplayTextProperty, value);
    }

    public bool IsReadOnly
    {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public bool IsEditing
    {
        get => _isEditing;
        private set => SetAndRaise(IsEditingProperty, ref _isEditing, value);
    }

    public string DraftText
    {
        get => ValueInput.Text ?? string.Empty;
        set => ValueInput.Text = value;
    }

    /// <summary>Raised after the two-way value binding has received a committed whole value.</summary>
    public event EventHandler<RoutedEventArgs>? ValueCommitted
    {
        add => AddHandler(ValueCommittedEvent, value);
        remove => RemoveHandler(ValueCommittedEvent, value);
    }

    public bool BeginEdit()
    {
        if (IsEditing || IsReadOnly || !IsEffectivelyEnabled)
        {
            return false;
        }

        _acceptedDraft = FormatNumericValue();
        IsEditing      = true;
        DraftText      = _acceptedDraft;
        Dispatcher.UIThread.Post(() =>
        {
            if (IsEditing && IsEffectivelyEnabled)
            {
                ValueInput.Focus();
                ValueInput.SelectAll();
            }
        }, DispatcherPriority.Input);
        return true;
    }

    public bool CommitEdit()
    {
        if (!IsEditing)
        {
            return false;
        }

        var value = 0d;
        var canCommit = !IsReadOnly && IsEffectivelyEnabled
                                    && SliderValueInput.TryNormalize(DraftText, Minimum, Maximum, out value);
        IsEditing = false;
        if (!canCommit)
        {
            DraftText = FormatNumericValue();
            return false;
        }

        SetCurrentValue(ValueProperty, value);
        RaiseEvent(new RoutedEventArgs(ValueCommittedEvent));
        DraftText = FormatNumericValue();
        return true;
    }

    public void CancelEdit()
    {
        if (IsEditing)
        {
            IsEditing = false;
            DraftText = FormatNumericValue();
        }
    }

    private string FormatNumericValue() => double.IsFinite(Value)
        ? Value.ToString("0.################", CultureInfo.InvariantCulture)
        : string.Empty;

    private void OnValueDoubleTapped(object? sender, TappedEventArgs e)
    {
        e.Handled = BeginEdit();
    }

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelEdit();
            e.Handled = true;
        }
    }

    private void OnInputLostFocus(object? sender, RoutedEventArgs e)
    {
        CommitEdit();
    }

    private void OnNumericTextInput(object? sender, TextInputEventArgs e)
    {
        var currentText = DraftText;
        var start = Math.Clamp(Math.Min(ValueInput.SelectionStart, ValueInput.SelectionEnd), 0, currentText.Length);
        var end = Math.Clamp(Math.Max(ValueInput.SelectionStart, ValueInput.SelectionEnd), start, currentText.Length);
        var proposedText = currentText[..start] + e.Text + currentText[end..];
        if (!SliderValueInput.IsNumericDraft(proposedText))
        {
            e.Handled = true;
        }
    }

    private void OnInputPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBox.TextProperty || !IsEditing || _isUpdatingInput)
        {
            return;
        }

        if (SliderValueInput.IsNumericDraft(DraftText))
        {
            _acceptedDraft = DraftText;
            return;
        }

        // Text property validation also covers paste and input-method updates,
        // which do not always arrive through the TextInput routed event.
        _isUpdatingInput = true;
        try
        {
            var caret = ValueInput.CaretIndex;
            DraftText             = _acceptedDraft;
            ValueInput.CaretIndex = Math.Clamp(caret, 0, _acceptedDraft.Length);
        }
        finally
        {
            _isUpdatingInput = false;
        }
    }

    private void OnEditorPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if ((e.Property == IsReadOnlyProperty || e.Property == IsEnabledProperty ||
             e.Property == IsEffectivelyEnabledProperty)
            && (IsReadOnly || !IsEffectivelyEnabled))
        {
            CancelEdit();
        }
    }
}
