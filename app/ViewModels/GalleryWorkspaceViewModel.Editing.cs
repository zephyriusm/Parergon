using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Fonts;

namespace Parergon.App.ViewModels;

public sealed partial class GalleryWorkspaceViewModel {
    private FontRegistry? _fieldFonts;
    private IFontFallbackHintService? _fieldFontHints;
    private GalleryFieldEditorViewModel? _batchSourceField;
    private IReadOnlyList<GalleryFieldEditorViewModel> _batchSourceFields = [];
    private AsyncRelayCommand? _applySelectedFieldsCommand;
    private AsyncRelayCommand? _resetAllFieldsCommand;
    private AsyncRelayCommand<string>? _resetFieldGroupCommand;
    private RelayCommand? _selectMatchingFieldsCommand;
    private RelayCommand? _clearFieldSelectionCommand;

    private void InitializeInstanceEditing(FontRegistry? fonts, IFontFallbackHintService? fontHints) {
        _fieldFonts = fonts;
        _fieldFontHints = fontHints;
    }

    public IReadOnlyList<GalleryFieldEditorViewModel> BatchSourceFields => _batchSourceFields;
    public int SelectedFieldCount => Fields.Count(editor => editor.IsSelected && editor.IsEditable);
    public GalleryFieldEditorViewModel? BatchSourceField {
        get => _batchSourceField;
        set {
            if (value is not null && !Fields.Contains(value)) return;
            if (SetProperty(ref _batchSourceField, value)) RefreshInstanceEditingState();
        }
    }
    private bool CanEditInstanceFields => !_disposed && !IsBusy && !Session.IsExporting && ActiveInstance is not null;
    private bool CanApplySelectedFields => CanEditInstanceFields && BatchSourceField is { IsEditable: true } source
        && SelectedFieldCount != 0 && Fields.Where(editor => editor.IsSelected).All(editor => editor.Field.Rule.Property == source.Field.Rule.Property);
    public AsyncRelayCommand ApplySelectedFieldsCommand => _applySelectedFieldsCommand ??= new(ApplySelectedFieldsAsync, () => CanApplySelectedFields);
    public AsyncRelayCommand ResetAllFieldsCommand => _resetAllFieldsCommand ??= new(() => ResetFieldsAsync(Fields.Where(editor => editor.IsEditable).ToArray()),
        () => CanEditInstanceFields && (ActiveInstance!.Overrides.Length != 0 || HasPendingInputs));
    public AsyncRelayCommand<string> ResetFieldGroupCommand => _resetFieldGroupCommand ??= new(group => ResetFieldsAsync(
        Fields.Where(editor => editor.IsEditable && InspectorGroup(editor) == group).ToArray()), _ => CanEditInstanceFields);
    public RelayCommand SelectMatchingFieldsCommand => _selectMatchingFieldsCommand ??= new(() => {
        if (BatchSourceField is not { } source) return;
        foreach (var editor in Fields) editor.IsSelected = editor.IsEditable && editor.Field.Rule.Property == source.Field.Rule.Property;
        RefreshInstanceEditingState();
    }, () => CanEditInstanceFields && BatchSourceField is not null);
    public RelayCommand ClearFieldSelectionCommand => _clearFieldSelectionCommand ??= new(() => {
        foreach (var editor in Fields) editor.IsSelected = false;
        RefreshInstanceEditingState();
    });

    private void RefreshInstanceEditingState() {
        var sources = Fields.Where(editor => editor.IsEditable).ToArray();
        if (!_batchSourceFields.SequenceEqual(sources)) {
            _batchSourceFields = sources;
            OnPropertyChanged(nameof(BatchSourceFields));
        }
        if (_batchSourceField is null || !Fields.Contains(_batchSourceField)) _batchSourceField = Fields.FirstOrDefault(editor => editor.IsEditable);
        foreach (var property in new[] { nameof(BatchSourceField), nameof(SelectedFieldCount), nameof(HasClosePendingInputs) }) OnPropertyChanged(property);
        _applySelectedFieldsCommand?.NotifyCanExecuteChanged();
        _resetAllFieldsCommand?.NotifyCanExecuteChanged();
        _resetFieldGroupCommand?.NotifyCanExecuteChanged();
        _selectMatchingFieldsCommand?.NotifyCanExecuteChanged();
    }

    private async Task ApplySelectedFieldsAsync() {
        if (!CanApplySelectedFields) return;
        try {
            var source = BatchSourceField!.Capture();
            var targets = Fields.Where(editor => editor.IsSelected).ToArray();
            var edits = targets.Select(editor => new GalleryFieldOverride(editor.Field.Target, editor.Field.Rule.Property, source.Value)).ToArray();
            await CommitFieldChangesAsync(edits, [], targets);
        } catch (Exception exception) { if (!_disposed) SetError(exception.Message); }
    }

    private async Task ApplyBufferedFieldsAsync(GalleryFieldEditorViewModel field) {
        if (!CanEditInstanceFields || !Fields.Contains(field)) return;
        try {
            var changed = Fields.Where(editor => editor.IsDirty).ToArray();
            if (changed.Length == 0) return;
            await CommitFieldChangesAsync(changed.Select(editor => editor.Capture()).ToArray(), [], changed);
        } catch (Exception exception) { if (!_disposed) SetError(exception.Message); }
    }

    private Task ResetSingleFieldAsync(GalleryFieldEditorViewModel field) => !Fields.Contains(field) ? Task.CompletedTask : ResetFieldsAsync([field]);
    private Task ResetFieldsAsync(IReadOnlyList<GalleryFieldEditorViewModel> fields) {
        if (!CanEditInstanceFields || fields.Count == 0) return Task.CompletedTask;
        return CommitFieldChangesAsync([], fields.Select(editor => new GalleryFieldKey(editor.Field.Target, editor.Field.Rule.Property)).ToArray(), fields);
    }

    private async Task CommitFieldChangesAsync(IReadOnlyList<GalleryFieldOverride> edits, IReadOnlyList<GalleryFieldKey> resets,
        IReadOnlyList<GalleryFieldEditorViewModel> affected) {
        if (!CanEditInstanceFields || Session.SelectedImage is not { WatermarkInstance: { } instance } photo) return;
        CancelAutoEdits();
        // Reset also discards the visible buffers, so undo must restore them.
        // Applying inputs keeps its existing history of the previously committed value.
        var before = CapturePhotoState(photo, resets.Count == 0 ? affected : null);
        var context = _contextRevision;
        var version = photo.Version;
        var editors = Fields.ToArray();
        var inputRevisions = affected.Select(editor => (Editor: editor, Revision: editor.InputRevision)).ToArray();
        var keys = affected.Select(editor => new GalleryFieldKey(editor.Field.Target, editor.Field.Rule.Property)).ToHashSet();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        SetBusy(true);
        try {
            var candidate = _instances.CaptureCandidate(instance, edits, resets);
            var input = Input(photo, candidate.Materialized.Snapshot, CapturePpi());
            await _renderer.ValidateAsync(input, cancellation.Token);
            var peers = await PreparePeerEditsAsync(photo, edits, resets, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (_disposed || context != _contextRevision || !Session.Images.Contains(photo) || photo.Version != version
                || !ReferenceEquals(photo.WatermarkInstance, instance) || !Equals(Session.CaptureMetadataOverride(photo), input.MetadataOverride)
                || inputRevisions.Any(item => item.Editor.InputRevision != item.Revision)) {
                throw new InvalidOperationException(Text("Gallery_StaleOperation", "The captured photos or inputs changed. Try again."));
            }
            var retained = editors.Where(editor => !keys.Contains(new(editor.Field.Target, editor.Field.Rule.Property)))
                .ToDictionary(editor => new GalleryFieldKey(editor.Field.Target, editor.Field.Rule.Property), editor => editor.CaptureInputBuffer());
            var current = ReferenceEquals(Session.SelectedImage, photo);
            CommitWithPeers(photo, instance, candidate, before, peers, () => {
                QueueEffectThumbnail(photo);
                ForgetFields(instance.InstanceId);
                if (current) RefreshFields();
                else _fieldEditors[instance.InstanceId] = (instance.EditRevision, _instances.GetFields(instance).Select(field =>
                    new GalleryFieldEditorViewModel(field, _instances.GetDeclaredValue(instance, field.Target, field.Rule.Property),
                        ApplyFieldAsync, ResetFieldAsync, _localization, _logos, instance.Snapshot.Definition, _fieldFonts, _fieldFontHints)).ToList());
                foreach (var editor in _fieldEditors[instance.InstanceId].Fields) {
                    if (retained.TryGetValue(new(editor.Field.Target, editor.Field.Rule.Property), out var buffer)) editor.RestoreInputBuffer(buffer);
                }
            });
            SetError("");
            RefreshInstanceEditingState();
            if (current) { InvalidatePreview(); RequestPreview(_currentSource); }
        } catch (OperationCanceledException) when (cancellation.IsCancellationRequested) {
        } catch (Exception exception) { if (!_disposed) SetError(exception.Message); }
        finally { SetBusy(false); RefreshInstanceEditingState(); }
    }
}
