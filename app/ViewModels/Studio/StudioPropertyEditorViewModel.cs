using System.Collections;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Services.Templates.Documents;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Studio;

public sealed record StudioPropertyOption(string Value, string Label);

public sealed class StudioPropertyInputException(StudioPropertyEditorViewModel editor, Exception innerException)
    : InvalidOperationException(innerException.Message, innerException)
{
    public StudioPropertyEditorViewModel Editor
    {
        get;
    } = editor;
}

/// <summary>A typed record editor. Its buffered text is independent of the published design.</summary>
public sealed class StudioPropertyEditorViewModel : ViewModelBase
{
    private readonly Type                           _declaredType;
    private          object?                        _source;
    private          StudioPropertyContext          _context;
    private readonly Action                         _changed;
    private readonly Func<PropertyInfo, bool>?      _include;
    private readonly bool                           _fixedKind;
    private readonly string?                        _capabilityProperty;
    private          Type                           _valueType;
    private          object?                        _workingSource;
    private          string                         _text = "";
    private          bool                           _boolean;
    private          bool                           _present;
    private          bool                           _inherited;
    private          bool                           _isExpanded;
    private          StudioPropertyOption?          _selectedOption;
    private          string                         _originalState = "";
    private          string                         _itemToken     = "";
    private          StudioPropertyEditorViewModel? _parent;
    private          string                         _errorMessage = "";

    internal StudioPropertyEditorViewModel(string name, string label, Type type, object? source,
        StudioPropertyContext context, Action changed, bool optional = false, bool fixedKind = false,
        Func<PropertyInfo, bool>? include = null, string? capabilityProperty = null)
    {
        Name                = name;
        Label               = label;
        _declaredType       = type;
        _valueType          = Nullable.GetUnderlyingType(type) ?? type;
        _source             = source;
        _workingSource      = source;
        _context            = context;
        _changed            = changed;
        _include            = include;
        _fixedKind          = fixedKind;
        _capabilityProperty = capabilityProperty;
        IsOptional          = optional || Nullable.GetUnderlyingType(type) is not null;
        _present            = source is not null;
        if (_valueType == typeof(JsonElement))
        {
            IsAllowedValue = true;
            _valueType     = StudioPropertySchema.ValueType(capabilityProperty ?? "node.enabled");
            if (source is JsonElement element &&
                element.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
            {
                _inherited = element.ValueKind == JsonValueKind.Object && element.TryGetProperty("mode", out var mode)
                                                                       && mode.GetString() == "inherit";
                _workingSource =
                    _inherited ? null : element.Deserialize(_valueType, TemplateDocumentSerializer.Options);
            }
            else
            {
                _workingSource = null;
            }

            _present = true;
        }

        IsStyle    = _valueType.IsGenericType && _valueType.GetGenericTypeDefinition() == typeof(StyleValue<>);
        CanInherit = IsStyle || IsAllowedValue && StudioPropertySchema.IsStyle(capabilityProperty ?? "");
        if (IsStyle && source is not null)
        {
            _inherited = (bool)_valueType.GetProperty(nameof(StyleValue<int>.Inherit))!.GetValue(source)!;
        }

        _workingSource ??= StudioPropertySchema.Default(_valueType, name, context);
        Options        =   BuildOptions();
        if (Options.Count != 0)
        {
            var value = HasTypeOptions
                ? _workingSource!.GetType().Name
                : Convert.ToString(_workingSource, CultureInfo.InvariantCulture) ?? "";
            _selectedOption = Options.FirstOrDefault(option => option.Value == value);
        }

        ReadScalar();
        BuildChildren();
        AddItemCommand    = new RelayCommand(AddItem, () => IsArray && _present);
        RemoveItemCommand = new RelayCommand(() => _parent?.RemoveItem(this), () => _parent?.IsArray == true);
        MoveUpItemCommand = new RelayCommand(() => _parent?.MoveItem(this, -1),
            () => _parent is { IsArray: true } parent && parent.Children.IndexOf(this) > 0);
        MoveDownItemCommand = new RelayCommand(() => _parent?.MoveItem(this, 1),
            () => _parent is { IsArray: true } parent && parent.Children.IndexOf(this) < parent.Children.Count - 1);
        _originalState = SerializeState();
    }

    public string Name
    {
        get;
    }

    public string Label
    {
        get;
    }

    public string Breadcrumb    => _parent is null ? Label : _parent.Breadcrumb + " / " + Label;
    public string ErrorMessage  => _errorMessage;
    public bool   HasError      => ErrorMessage.Length != 0;
    public string OriginalState => _originalState;

    public ObservableCollection<StudioPropertyEditorViewModel> Children
    {
        get;
    } = [];

    public IReadOnlyList<StudioPropertyOption> Options
    {
        get;
        private set;
    }

    public bool IsOptional
    {
        get;
    }

    public bool IsStyle
    {
        get;
    }

    public bool IsAllowedValue
    {
        get;
    }

    public bool CanInherit
    {
        get;
    }

    public bool IsReadOnly
    {
        get;
        private set;
    }

    public string ReadOnlyValue => _text;

    public bool IsArray =>
        _valueType.IsGenericType && _valueType.GetGenericTypeDefinition() == typeof(ImmutableArray<>);

    public bool IsBoolean => _valueType == typeof(bool);

    public bool IsText =>
        _valueType == typeof(string) && Options.Count == 0 || StudioPropertySchema.IsNumber(_valueType);

    public bool HasOptions => Options.Count != 0;
    public bool HasTypeOptions => !_fixedKind && StudioPropertySchema.Kinds(_valueType).Count != 0;
    public bool HasChildren => _present && !_inherited && Children.Count != 0;
    public IEnumerable<StudioPropertyEditorViewModel> VisibleChildren => _isExpanded && HasChildren ? Children : [];
    public bool ShowText => _present && !_inherited && IsText && !IsReadOnly;
    public bool ShowBoolean => _present && !_inherited && IsBoolean && !IsReadOnly;
    public bool ShowOptions => _present && !_inherited && HasOptions && !IsReadOnly;
    public bool ShowInherit => _present && CanInherit;
    public bool CanRemove => _parent?.IsArray == true;
    public bool HasChanges => SerializeState() != _originalState;

    public RelayCommand AddItemCommand
    {
        get;
    }

    public RelayCommand RemoveItemCommand
    {
        get;
    }

    public RelayCommand MoveUpItemCommand
    {
        get;
    }

    public RelayCommand MoveDownItemCommand
    {
        get;
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (SetProperty(ref _isExpanded, value))
            {
                OnPropertyChanged(nameof(VisibleChildren));
            }
        }
    }

    public string TextValue
    {
        get => _text;
        set
        {
            if (SetProperty(ref _text, value ?? ""))
            {
                Changed();
            }
        }
    }

    public bool BooleanValue
    {
        get => _boolean;
        set
        {
            if (SetProperty(ref _boolean, value))
            {
                Changed();
            }
        }
    }

    public bool IsPresent
    {
        get => _present;
        set
        {
            if (SetProperty(ref _present, value))
            {
                if (value)
                {
                    IsExpanded = true;
                }

                NotifyShape();
                Changed();
            }
        }
    }

    public bool IsInherited
    {
        get => _inherited;
        set
        {
            if (SetProperty(ref _inherited, value))
            {
                NotifyShape();
                Changed();
            }
        }
    }

    public StudioPropertyOption? SelectedOption
    {
        get => _selectedOption;
        set
        {
            if (value is null || !SetProperty(ref _selectedOption, value))
            {
                return;
            }

            if (HasTypeOptions)
            {
                var kind = StudioPropertySchema.Kinds(_valueType).Single(type => type.Name == value.Value);
                _workingSource = StudioPropertySchema.Default(kind, Name, _context);
                BuildChildren();
                IsExpanded = true;
            }

            Changed();
        }
    }

    public StudioPropertyEditorViewModel? Find(params string[] names)
    {
        StudioPropertyEditorViewModel? current = this;
        foreach (var name in names)
        {
            current = current?.Children.FirstOrDefault(child => child.Name == name);
        }

        return current;
    }

    internal object? BuildValue(object? current)
    {
        try
        {
            return BuildValueCore(current);
        }
        catch (StudioPropertyInputException)
        {
            throw;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or FormatException
                                              or OverflowException)
        {
            throw new StudioPropertyInputException(this, exception);
        }
    }

    internal void SetError(string message)
    {
        SetProperty(ref _errorMessage, message, nameof(ErrorMessage));
        OnPropertyChanged(nameof(HasError));
    }

    private object? BuildValueCore(object? current)
    {
        if (IsReadOnly)
        {
            return current;
        }

        if (!HasChanges)
        {
            return current;
        }

        if (ReplacesWholeValue(current))
        {
            var desired = BuildEditedValue(_source);
            if (!SameValue(current, _source) && !SameValue(current, desired))
            {
                throw new InvalidOperationException(
                    $"{Label}: both editors changed this value. Apply or discard one set of edits first. / 两个编辑器同时修改了此值，请先应用或丢弃其中一组输入。");
            }

            return SameValue(current, desired) ? current : desired;
        }

        return BuildEditedValue(current);
    }

    private bool ReplacesWholeValue(object? current)
    {
        if (IsArray || IsAllowedValue || _valueType == typeof(string) || IsBoolean || _valueType.IsEnum
            || StudioPropertySchema.IsNumber(_valueType))
        {
            return true;
        }

        if (IsOptional && (!_present || _source is null))
        {
            return true;
        }

        if (_source is not null && current?.GetType() != _source.GetType())
        {
            return true;
        }

        if (HasTypeOptions && _selectedOption?.Value != _source?.GetType().Name)
        {
            return true;
        }

        if (IsStyle && _source is not null)
        {
            var inherit           = _valueType.GetProperty("Inherit")!;
            var originalInherited = (bool)inherit.GetValue(_source)!;
            return originalInherited != _inherited ||
                   current is not null && originalInherited != (bool)inherit.GetValue(current)!;
        }

        return false;
    }

    private bool SameValue(object? left, object? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        return JsonElement.DeepEquals(
            JsonSerializer.SerializeToElement(left, _declaredType, TemplateDocumentSerializer.Options),
            JsonSerializer.SerializeToElement(right, _declaredType, TemplateDocumentSerializer.Options));
    }

    private object? BuildEditedValue(object? current)
    {
        if (!_present && IsOptional)
        {
            return null;
        }

        if (IsAllowedValue)
        {
            if (_inherited && CanInherit)
            {
                return JsonSerializer.SerializeToElement(new { mode = "inherit" });
            }

            object? typed = null;
            if (current is JsonElement element &&
                element.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
            {
                try
                {
                    typed = element.Deserialize(_valueType, TemplateDocumentSerializer.Options);
                }
                catch (JsonException)
                {
                }
            }

            return JsonSerializer.SerializeToElement(BuildTypedValue(typed), _valueType,
                TemplateDocumentSerializer.Options);
        }

        return BuildTypedValue(current);
    }

    private object? BuildTypedValue(object? current)
    {
        if (IsStyle)
        {
            var style        = StudioPropertySchema.Clone(current ?? _workingSource!);
            var wasInherited = (bool)_valueType.GetProperty("Inherit")!.GetValue(style)!;
            _valueType.GetProperty("Inherit")!.SetValue(style, _inherited);
            var payload = _valueType.GetProperty("Value")!;
            payload.SetValue(style, _inherited
                ? (_valueType.GenericTypeArguments[0].IsValueType
                    ? Activator.CreateInstance(_valueType.GenericTypeArguments[0])
                    : null)
                : Children[0]
                    .BuildValue((wasInherited ? null : payload.GetValue(style)) ?? Children[0]._workingSource));
            return style;
        }

        if (_valueType == typeof(string))
        {
            return HasOptions ? _selectedOption?.Value ?? _text : _text;
        }

        if (IsBoolean)
        {
            return _boolean;
        }

        if (_valueType.IsEnum)
        {
            return Enum.Parse(_valueType, _selectedOption?.Value ?? _workingSource!.ToString()!);
        }

        if (StudioPropertySchema.IsNumber(_valueType))
        {
            if (!double.TryParse(_text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
                !double.IsFinite(number))
            {
                throw new InvalidOperationException($"{Label}: enter a finite number.");
            }

            if (_valueType == typeof(int) &&
                (number != Math.Truncate(number) || number < int.MinValue || number > int.MaxValue))
            {
                throw new InvalidOperationException($"{Label}: enter a whole number in range.");
            }

            return Convert.ChangeType(number, _valueType, CultureInfo.InvariantCulture);
        }

        if (IsArray)
        {
            var currentItems = current is IEnumerable values ? values.Cast<object?>().ToArray() : [];
            var items = Children.Select(child =>
            {
                object? value = child._source is SharedTextStyle ? child._workingSource : child._source;
                if (child._itemToken.StartsWith("original:", StringComparison.Ordinal)
                    && int.TryParse(child._itemToken[9..], out var index))
                {
                    if (index < currentItems.Length)
                    {
                        value = currentItems[index];
                    }
                }

                return child.BuildValue(value);
            }).ToArray();
            return StudioPropertySchema.Array(_valueType.GenericTypeArguments[0], items);
        }

        var type = HasTypeOptions
            ? StudioPropertySchema.Kinds(_valueType).Single(kind => kind.Name == _selectedOption!.Value)
            : _workingSource!.GetType();
        var valueSource = current?.GetType() == type ? current : StudioPropertySchema.Default(type, Name, _context);
        var candidate   = StudioPropertySchema.Clone(valueSource!);
        foreach (var child in Children)
        {
            var property = type.GetProperty(child.Name)!;
            if (child.HasChanges)
            {
                property.SetValue(candidate, child.BuildValue(property.GetValue(candidate)));
            }
        }

        return candidate;
    }

    /// <summary>
    /// Takes the values of an editor built from the newly published design while keeping this
    /// instance alive, so bound controls keep focus, caret and expansion. Fails when the shapes differ.
    /// </summary>
    internal bool TryAdopt(StudioPropertyEditorViewModel fresh)
    {
        if (!SameShape(fresh))
        {
            return false;
        }

        Adopt(fresh);
        NotifyAdopted();
        return true;
    }

    internal bool SameShape(StudioPropertyEditorViewModel fresh) => Name == fresh.Name &&
                                                                    _declaredType == fresh._declaredType
                                                                    && _valueType == fresh._valueType &&
                                                                    Children.Count == fresh.Children.Count
                                                                    && Children.Zip(fresh.Children).All(pair =>
                                                                        pair.First.SameShape(pair.Second));

    private void Adopt(StudioPropertyEditorViewModel fresh)
    {
        for (var index = 0; index < Children.Count; index++)
        {
            Children[index].Adopt(fresh.Children[index]);
        }

        // A number typed as "24.0" stays as typed while it means the published value.
        var keepText = StudioPropertySchema.IsNumber(_valueType) && _text != fresh._text
                                                                 && double.TryParse(_text, NumberStyles.Float,
                                                                     CultureInfo.InvariantCulture, out var typed)
                                                                 && double.TryParse(fresh._text, NumberStyles.Float,
                                                                     CultureInfo.InvariantCulture, out var published) &&
                                                                 typed == published;
        _source        = fresh._source;
        _workingSource = fresh._workingSource;
        _context       = fresh._context;
        _present       = fresh._present;
        _inherited     = fresh._inherited;
        _boolean       = fresh._boolean;
        _itemToken     = fresh._itemToken;
        if (!keepText)
        {
            _text = fresh._text;
        }

        IsReadOnly = fresh.IsReadOnly;
        if (!Options.Select(option => (option.Value, option.Label))
                .SequenceEqual(fresh.Options.Select(option => (option.Value, option.Label))))
        {
            Options         = fresh.Options;
            _selectedOption = fresh._selectedOption;
        }
        else
        {
            _selectedOption = Options.FirstOrDefault(option => option.Value == fresh._selectedOption?.Value);
        }

        _errorMessage  = "";
        _originalState = SerializeState();
    }

    private void NotifyAdopted()
    {
        foreach (var child in Children)
        {
            child.NotifyAdopted();
        }

        foreach (var property in new[]
                 {
                     nameof(TextValue), nameof(BooleanValue), nameof(IsPresent), nameof(IsInherited),
                     nameof(Options), nameof(SelectedOption), nameof(HasChanges), nameof(IsReadOnly),
                     nameof(ReadOnlyValue), nameof(ErrorMessage), nameof(HasError)
                 })
        {
            OnPropertyChanged(property);
        }

        NotifyShape();
    }

    internal object? BuildBufferedValue() => BuildEditedValue(_source);

    internal string SerializeState() => JsonSerializer.Serialize(State());

    internal void RestoreState(string text)
    {
        var state = JsonSerializer.Deserialize<StudioPropertyBuffer>(text)
                    ?? throw new InvalidOperationException("The buffered property input cannot be empty.");
        Restore(state);
        NotifyRestoredState();
    }

    private void NotifyRestoredState()
    {
        foreach (var child in Children)
        {
            child.NotifyRestoredState();
        }

        foreach (var property in new[]
                 {
                     nameof(TextValue), nameof(BooleanValue), nameof(IsPresent), nameof(IsInherited),
                     nameof(SelectedOption), nameof(HasChanges)
                 })
        {
            OnPropertyChanged(property);
        }

        NotifyShape();
    }

    private StudioPropertyBuffer State() => new(_text, _boolean, _present, _inherited, _selectedOption?.Value,
        _itemToken, Children.Select(child => child.State()).ToArray());

    private void Restore(StudioPropertyBuffer state)
    {
        _text      = state.Text;
        _boolean   = state.Boolean;
        _present   = state.Present;
        _inherited = state.Inherited;
        _itemToken = state.Token;
        if (HasOptions)
        {
            _selectedOption = Options.FirstOrDefault(option => option.Value == state.Option) ?? _selectedOption;
            if (HasTypeOptions && _selectedOption is not null &&
                _workingSource!.GetType().Name != _selectedOption.Value)
            {
                _workingSource = StudioPropertySchema.Default(StudioPropertySchema.Kinds(_valueType)
                    .Single(type => type.Name == _selectedOption.Value), Name, _context);
                BuildChildren();
            }
        }

        if (IsArray)
        {
            var originals = Children.ToArray();
            Children.Clear();
            foreach (var childState in state.Children)
            {
                var child = originals.FirstOrDefault(item => item._itemToken == childState.Token)
                            ?? CreateItem(NewItemDefault(), childState.Token);
                child.Restore(childState);
                if (child._workingSource is SharedTextStyle style &&
                    childState.Token.StartsWith("added:", StringComparison.Ordinal))
                {
                    child._workingSource = style with
                    {
                        StyleId = child.Find(nameof(SharedTextStyle.StyleId))!.TextValue
                    };
                }

                Children.Add(child);
            }
        }
        else
        {
            for (var index = 0; index < Math.Min(Children.Count, state.Children.Length); index++)
            {
                Children[index].Restore(state.Children[index]);
            }
        }
    }

    private IReadOnlyList<StudioPropertyOption> BuildOptions()
    {
        if (HasTypeOptions)
        {
            return StudioPropertySchema.Kinds(_valueType)
                .Select(type => new StudioPropertyOption(type.Name, StudioPropertySchema.TypeLabel(type, _context)))
                .ToArray();
        }

        if (_valueType.IsEnum)
        {
            return Enum.GetNames(_valueType).Select(value =>
                new StudioPropertyOption(value, StudioPropertySchema.EnumLabel(_valueType, value, _context))).ToArray();
        }

        if (_valueType != typeof(string))
        {
            return [];
        }

        if (_capabilityProperty == "text.font.fallbackFamilyIds")
        {
            return _context.FontFamilies.Select(value => new StudioPropertyOption(value, value)).ToArray();
        }

        return _context.Choices(Name, _parent?._valueType).Select(value => new StudioPropertyOption(value, value))
            .ToArray();
    }

    private void ReadScalar()
    {
        if (_valueType == typeof(string))
        {
            _text = _workingSource as string ?? "";
        }
        else if (IsBoolean)
        {
            _boolean = (bool)_workingSource!;
        }
        else if (StudioPropertySchema.IsNumber(_valueType))
        {
            _text = Convert.ToString(_workingSource, CultureInfo.InvariantCulture) ?? "0";
        }
    }

    private void BuildChildren()
    {
        Children.Clear();
        if (IsStyle)
        {
            var type = _valueType.GenericTypeArguments[0];
            var source = (_inherited ? null : _workingSource!.GetType().GetProperty("Value")!.GetValue(_workingSource))
                         ?? StudioPropertySchema.Default(type, Name, _context);
            Children.Add(new("Value",
                _context.Localization is null ? "Value / 值" : StudioPropertySchema.Label("Value", _context), type,
                source, _context, Changed) { _parent = this });
        }
        else if (IsArray)
        {
            var items = _workingSource is IEnumerable values ? values.Cast<object?>().ToArray() : [];
            for (var index = 0; index < items.Length; index++)
            {
                Children.Add(CreateItem(items[index], "original:" + index));
            }
        }
        else if (!IsText && !IsBoolean && !_valueType.IsEnum && _valueType != typeof(string))
        {
            var type = _workingSource!.GetType();
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                         .Where(property => property.SetMethod is not null))
            {
                if (_include?.Invoke(property) == false)
                {
                    continue;
                }

                var optional = Nullable.GetUnderlyingType(property.PropertyType) is not null
                               || new NullabilityInfoContext().Create(property).ReadState == NullabilityState.Nullable;
                var capabilityProperty = type == typeof(CapabilityRule)
                    ? (string?)type.GetProperty(nameof(CapabilityRule.Property))!.GetValue(_workingSource)
                    : _capabilityProperty;
                var child = new StudioPropertyEditorViewModel(property.Name,
                    StudioPropertySchema.Label(property.Name, _context),
                    property.PropertyType, property.GetValue(_workingSource), _context, Changed, optional,
                    fixedKind: property.PropertyType == typeof(ContainerLayoutSpec),
                    capabilityProperty: capabilityProperty) { _parent = this };
                // Structural identities are managed by explicit composition commands; capability targets are references.
                if (property.Name is "NodeId" or "InfoBarId" && !typeof(CapabilityTarget).IsAssignableFrom(type))
                {
                    continue;
                }

                // An InfoBar and its content tree are edited in their own sections, not inside the frame side.
                if (property.Name is "Children" or "Root" ||
                    type == typeof(InfoBarFrameEdge) && property.Name == nameof(InfoBarFrameEdge.Bar))
                {
                    continue;
                }

                if (type == typeof(SharedTextStyle) && property.Name == nameof(SharedTextStyle.StyleId))
                {
                    child.IsReadOnly = true;
                }

                if (type == typeof(TemplateEntryMetadata) && property.Name == nameof(TemplateEntryMetadata.Category))
                {
                    child.IsReadOnly = true;
                    child._text      = child._workingSource?.ToString() ?? "";
                }

                child.Options = child.BuildOptions();
                if (child._valueType == typeof(string) && child.Options.Count != 0)
                {
                    child._selectedOption = child.Options.FirstOrDefault(option => option.Value == child._text);
                    child._originalState  = child.SerializeState();
                }

                Children.Add(child);
            }
        }

        NotifyShape();
    }

    private StudioPropertyEditorViewModel CreateItem(object? value, string token)
    {
        var child = new StudioPropertyEditorViewModel("Item",
            _context.Localization is null ? "Item / 项目" : StudioPropertySchema.Label("Item", _context),
            _valueType.GenericTypeArguments[0], value,
            _context, Changed, capabilityProperty: CurrentCapabilityProperty()) { _parent = this, _itemToken = token };
        child._originalState = child.SerializeState();
        return child;
    }

    private string? CurrentCapabilityProperty() => _parent?._valueType == typeof(CapabilityRule)
        ? _parent.Children.FirstOrDefault(child => child.Name == "Property")?.SelectedOption?.Value
          ?? _parent.Children.FirstOrDefault(child => child.Name == "Property")?.TextValue ?? _capabilityProperty
        : _capabilityProperty;

    private object? NewItemDefault()
    {
        var element = _valueType.GenericTypeArguments[0];
        return element == typeof(JsonElement)
            ? JsonSerializer.SerializeToElement(
                StudioPropertySchema.Default(
                    StudioPropertySchema.ValueType(CurrentCapabilityProperty() ?? "node.enabled"), Name, _context),
                StudioPropertySchema.ValueType(CurrentCapabilityProperty() ?? "node.enabled"),
                TemplateDocumentSerializer.Options)
            : StudioPropertySchema.Default(element, Name, _context);
    }

    private void AddItem()
    {
        Children.Add(CreateItem(NewItemDefault(), "added:" + Guid.NewGuid().ToString("N")));
        IsExpanded = true;
        NotifyShape();
        Changed();
    }

    private void RemoveItem(StudioPropertyEditorViewModel child)
    {
        Children.Remove(child);
        NotifyShape();
        Changed();
    }

    private void MoveItem(StudioPropertyEditorViewModel child, int offset)
    {
        var index       = Children.IndexOf(child);
        var destination = index + offset;
        if (index < 0 || destination < 0 || destination >= Children.Count)
        {
            return;
        }

        Children.Move(index, destination);
        Changed();
    }

    private void Changed()
    {
        if (Name == "Property" && _parent?._valueType == typeof(CapabilityRule))
        {
            var values = _parent.Children.FirstOrDefault(child => child.Name == "AllowedValues");
            if (values is not null)
            {
                values.Children.Clear();
                values.NotifyShape();
            }
        }

        foreach (var child in Children)
        {
            child.MoveUpItemCommand.NotifyCanExecuteChanged();
            child.MoveDownItemCommand.NotifyCanExecuteChanged();
        }

        _changed();
        OnPropertyChanged(nameof(HasChanges));
    }

    private void NotifyShape()
    {
        foreach (var name in new[]
                 {
                     nameof(HasChildren), nameof(VisibleChildren), nameof(ShowText), nameof(ShowBoolean),
                     nameof(ShowOptions), nameof(ShowInherit), nameof(CanRemove)
                 })
        {
            OnPropertyChanged(name);
        }
    }

    private sealed record StudioPropertyBuffer(
        string Text,
        bool Boolean,
        bool Present,
        bool Inherited,
        string? Option,
        string Token,
        StudioPropertyBuffer[] Children);
}

internal sealed class StudioPropertyContext(
    TemplateDefinition? definition,
    IReadOnlyList<string>? fontFamilies = null,
    Parergon.App.Services.Localization.ILocalizationService? localization = null)
{
    public TemplateDefinition? Definition
    {
        get;
    } = definition;

    /// <summary>When present, labels are shown in the interface language alone.</summary>
    public Parergon.App.Services.Localization.ILocalizationService? Localization
    {
        get;
    } = localization;

    public IReadOnlyList<string> FontFamilies
    {
        get;
    } = fontFamilies ?? [];

    public IEnumerable<string> Choices(string name, Type? owner) => name switch
    {
        "Property" when owner == typeof(CapabilityRule) => StudioPropertySchema.Properties.Keys,
        "Field" => MetadataFieldNames.All,
        "FamilyId" => FontFamilies,
        "NodeId" => Definition?.InfoBars.SelectMany(bar => Nodes(bar.Root)).Select(node => node.NodeId) ?? [],
        "InfoBarId" => Definition?.InfoBars.Select(bar => bar.Id) ?? [],
        "StyleId" when owner != typeof(SharedTextStyle) => Definition?.TextStyles.Select(style => style.StyleId) ?? [],
        _ => [],
    };

    private static IEnumerable<DesignNode> Nodes(DesignNode node)
    {
        yield return node;
        if (node is ContainerNode container)
        {
            foreach (var slot in container.Children)
            {
                foreach (var child in Nodes(slot.Node))
                {
                    yield return child;
                }
            }
        }
    }
}

internal static class StudioPropertySchema
{
    private static readonly MethodInfo CloneMethod =
        typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static readonly MethodInfo ArrayMethod =
        typeof(StudioPropertySchema).GetMethod(nameof(CreateArray), BindingFlags.Static | BindingFlags.NonPublic)!;

    internal static readonly IReadOnlyDictionary<string, Type> Properties =
        new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            ["canvas.photoCornerRadius"]      = typeof(double),
            ["canvas.photoShadow"]            = typeof(double),
            ["frame.borderThickness"]         = typeof(double),
            ["frame.topBarThickness"]         = typeof(double),
            ["frame.rightBarThickness"]       = typeof(double),
            ["frame.bottomBarThickness"]      = typeof(double),
            ["frame.leftBarThickness"]        = typeof(double),
            ["text.content"]                  = typeof(DesignTextContent),
            ["text.font.familyId"]            = typeof(string),
            ["text.font.weight"]              = typeof(int),
            ["text.font.slant"]               = typeof(FontSlant),
            ["text.font.fallbackFamilyIds"]   = typeof(ImmutableArray<string>),
            ["text.fontSize"]                 = typeof(DesignFontSize),
            ["text.lineHeight"]               = typeof(LineHeight),
            ["text.foreground"]               = typeof(ForegroundSpec),
            ["text.align"]                    = typeof(TextAlignment),
            ["node.enabled"]                  = typeof(bool),
            ["node.size.width"]               = typeof(AxisSize),
            ["node.size.height"]              = typeof(AxisSize),
            ["graphic.source"]                = typeof(LogoSourceSpec),
            ["graphic.tint"]                  = typeof(GraphicTint),
            ["graphic.opacity"]               = typeof(double),
            ["container.padding"]             = typeof(Insets),
            ["container.background"]          = typeof(BackgroundSpec),
            ["container.border"]              = typeof(ContainerBorder),
            ["container.radius"]              = typeof(double),
            ["stack.gap"]                     = typeof(double),
            ["stack.separator"]               = typeof(SeparatorSpec),
            ["stack.direction"]               = typeof(StackDirection),
            ["stack.crossAlign"]              = typeof(CrossAlignment),
            ["placement.width"]               = typeof(AxisSize),
            ["placement.height"]              = typeof(AxisSize),
            ["placement.thickness"]           = typeof(AxisSize),
            ["placement.anchor"]              = typeof(OverlayAnchor),
            ["placement.offset"]              = typeof(DesignOffset),
            ["placement.reference"]           = typeof(OverlayReference),
            ["placement.clip"]                = typeof(OverlayClip),
            ["placement.inset"]               = typeof(Insets),
            ["placement.emptyBehavior"]       = typeof(EmptyBehavior),
            ["formatting.locale"]             = typeof(string),
            ["formatting.cameraModelSymbols"] = typeof(bool),
            ["formatting.onMissing"]          = typeof(MissingValuePolicy),
        };

    public static Type ValueType(string property) => Properties.TryGetValue(property, out var type)
        ? type
        : throw new InvalidOperationException(
            "Choose a supported capability property before editing its allowed values.");

    public static bool IsStyle(string property) =>
        property.StartsWith("text.", StringComparison.Ordinal) && property != "text.content";

    public static bool IsNumber(Type type) => type == typeof(double) || type == typeof(int) || type == typeof(float) ||
                                              type == typeof(long);

    public static object Clone(object source) => CloneMethod.Invoke(source, null)!;

    public static object Array(Type elementType, IEnumerable<object?> values) =>
        ArrayMethod.MakeGenericMethod(elementType).Invoke(null, [values])!;

    private static ImmutableArray<T> CreateArray<T>(IEnumerable<object?> values) =>
        values.Select(value => (T)value!).ToImmutableArray();

    public static IReadOnlyList<Type> Kinds(Type type)
    {
        if (type == typeof(DesignLength))
        {
            return [typeof(AbsoluteLength), typeof(RelativeLength)];
        }

        if (type == typeof(VisibilityCondition))
        {
            return [typeof(AlwaysVisible), typeof(MetadataPresentVisibility)];
        }

        return type.GetCustomAttributes<JsonDerivedTypeAttribute>().Select(attribute => attribute.DerivedType)
            .ToArray();
    }

    public static object? Default(Type type, string name, StudioPropertyContext context, int depth = 0)
    {
        if (depth > 16)
        {
            throw new InvalidOperationException("The property nesting is too deep.");
        }

        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(string))
        {
            return name switch
            {
                "Color" => "#FF111111",
                "Locale" => "en-US",
                "Format" => "G",
                "Unit" => "none",
                "Field" => MetadataFieldNames.CameraModel,
                "Property" => "formatting.cameraModelSymbols",
                "StyleId" => Guid.NewGuid().ToString("N"),
                "NodeId" => context.Definition?.InfoBars.FirstOrDefault()?.Root.NodeId ?? "",
                "InfoBarId" => context.Definition?.InfoBars.FirstOrDefault()?.Id ?? "",
                "FamilyId" => "montserrat",
                _ => "",
            };
        }

        if (type == typeof(bool))
        {
            return false;
        }

        if (type.IsEnum)
        {
            return Activator.CreateInstance(type);
        }

        if (IsNumber(type))
        {
            return Convert.ChangeType(name is "Weight" ? 400 : name is "Opacity" ? 1 : 0, type,
                CultureInfo.InvariantCulture);
        }

        if (type == typeof(JsonElement))
        {
            return JsonSerializer.SerializeToElement(false);
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>))
        {
            return Array(type.GenericTypeArguments[0], []);
        }

        if (type == typeof(AxisSize))
        {
            return new ContentAxisSize();
        }

        if (type.IsAbstract)
        {
            return Default(Kinds(type)[0], name, context, depth + 1);
        }

        if (type == typeof(DesignFontSize))
        {
            return new DesignFontSize { Value = 24 };
        }

        if (type == typeof(AbsoluteLength))
        {
            return new AbsoluteLength(0);
        }

        if (type == typeof(RelativeLength))
        {
            return new RelativeLength(0, LengthReference.ParentWidth);
        }

        if (type == typeof(MetadataPresentVisibility))
        {
            return new MetadataPresentVisibility(MetadataFieldNames.CameraModel);
        }

        if (type == typeof(CapabilityRule))
        {
            return new CapabilityRule
            {
                Target   = new TemplateCapabilityTarget(),
                Property = "formatting.cameraModelSymbols",
                Mode     = CapabilityMode.Editable
            };
        }

        if (type == typeof(DateTimeFormatter))
        {
            return new DateTimeFormatter { Format = "yyyy-MM-dd" };
        }

        // Choosing "InfoBar" for a frame side creates the InfoBar that side owns.
        if (type == typeof(InfoBarFrameEdge))
        {
            return new InfoBarFrameEdge
            {
                Bar = new FrameInfoBar
                {
                    Id        = Guid.NewGuid().ToString("N"),
                    Thickness = new ContentAxisSize { Min = new AbsoluteLength(64), Max = new AbsoluteLength(160) },
                    Root = new ContainerNode
                    {
                        NodeId = Guid.NewGuid().ToString("N"),
                        Layout = new StackLayout { Direction = StackDirection.Horizontal }
                    },
                }
            };
        }

        var value = Activator.CreateInstance(type) ??
                    throw new InvalidOperationException("This property has no editable value.");
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(property => property.SetMethod is not null))
        {
            var existing = property.GetValue(value);
            if (property.PropertyType.IsGenericType && property.PropertyType.GetGenericTypeDefinition() ==
                                                    typeof(ImmutableArray<>)
                                                    && existing is not null &&
                                                    (bool)property.PropertyType.GetProperty("IsDefault")!.GetValue(
                                                        existing)!)
            {
                property.SetValue(value, Array(property.PropertyType.GenericTypeArguments[0], []));
                continue;
            }

            if (existing is not null)
            {
                continue;
            }

            if (new NullabilityInfoContext().Create(property).ReadState == NullabilityState.Nullable)
            {
                continue;
            }

            property.SetValue(value, Default(property.PropertyType, property.Name, context, depth + 1));
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(StyleValue<>))
        {
            type.GetProperty("Value")!.SetValue(value, Default(type.GenericTypeArguments[0], name, context, depth + 1));
        }

        return value;
    }

    public static string TypeLabel(Type type, StudioPropertyContext? context = null)
    {
        var name = type.Name.Replace("Spec", "", StringComparison.Ordinal);
        return context?.Localization is { } localization
            ? localization.Get("StudioType_" + name, Words(name))
            : Label(name);
    }

    public static string EnumLabel(Type type, string value, StudioPropertyContext? context = null) =>
        context?.Localization is { } localization
            ? localization.Get("StudioEnum_" + type.Name + "_" + value, Words(value))
            : Label(value);

    public static string Label(string name, StudioPropertyContext? context) =>
        context?.Localization is { } localization ? localization.Get("StudioProp_" + name, Words(name)) : Label(name);

    private static string Words(string name) => Regex.Replace(name, "(?<=[a-z0-9])([A-Z])", " $1");

    public static string Label(string name) => name switch
    {
        "Canvas" => "Canvas / 画布",
        "Background" => "Background / 背景",
        "RootTextStyle" => "Default text style / 默认文字样式",
        "TextStyles" => "Shared text styles / 共享文字样式",
        "Formatting" => "Formatting / 格式化",
        "Frame" => "Frame / 边框",
        "TextStyle" => "Text style / 文字样式",
        "StyleId" => "Shared style / 共享样式",
        "Visibility" => "Visibility / 可见条件",
        "Content" => "Text content / 文字内容",
        "Segments" => "Segments / 文字片段",
        "Formatter" => "Formatter / 格式器",
        "OnMissing" => "Missing value / 缺失策略",
        "Size" => "Size / 尺寸",
        "Layout" => "Layout / 布局",
        "Rules" => "Rules / 能力规则",
        "Target" => "Target / 目标",
        "Property" => "Property / 属性",
        "Mode" => "Permission / 权限",
        "AllowedValues" => "Allowed values / 允许值",
        "AllowedUnits" => "Allowed units / 允许单位",
        "Range" => "Range / 范围",
        "Ranges" => "Ranges by unit / 各单位范围",
        "InfoBarId" => "InfoBar / 内容栏",
        "PlacementId" => "Placement / 放置",
        "NodeId" => "Node / 节点",
        "PhotoCornerRadius" => "Photo corner radius / 照片圆角",
        "PhotoShadow" => "Photo shadow / 照片阴影",
        "MinimumAspectRatio" => "Minimum aspect ratio / 最小宽高比",
        "FontSize" => "Font size / 字号",
        "Inherit" => "Inherit / 继承",
        "FamilyId" => "Font family / 字体族",
        "Alignment" => "Paragraph alignment / 段落对齐",
        "DisplayName" => "Display name / 显示名称",
        _ => Regex.Replace(name, "(?<=[a-z0-9])([A-Z])", " $1"),
    };
}
