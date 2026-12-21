using System.Collections.Immutable;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Images;
using Parergon.App.Models.Rendering;
using Parergon.App.Models.Templates.Gallery;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    private sealed record PhotoState(
        ImageItemViewModel Photo,
        GalleryWatermarkInstance? Instance,
        PhotoCropSpec Crop,
        ImmutableArray<GalleryFieldOverride> Overrides,
        Dictionary<GalleryFieldKey, GalleryFieldEditorViewModel.InputBuffer> Inputs,
        Dictionary<GalleryFieldKey, string> InputErrors,
        (string Photo, string Template, string Snapshot)[] CacheKeys);

    private sealed record PhotoChange(PhotoState[] Before, PhotoState[] After);

    private readonly Dictionary<string, PhotoState> _initialPhotoStates = new(StringComparer.Ordinal);
    private readonly List<PhotoChange>              _undoHistory        = [];
    private readonly List<PhotoChange>              _redoHistory        = [];
    private          RelayCommand?                  _undoCommand;
    private          RelayCommand?                  _redoCommand;
    private          RelayCommand?                  _restorePhotoCommand;

    public RelayCommand UndoCommand => _undoCommand ??= new(() => TravelHistory(_undoHistory, _redoHistory, undo: true),
        () => CanTravelHistory && CurrentHistoryIndex(_undoHistory) >= 0);

    public RelayCommand RedoCommand => _redoCommand ??= new(
        () => TravelHistory(_redoHistory, _undoHistory, undo: false),
        () => CanTravelHistory && CurrentHistoryIndex(_redoHistory) >= 0);

    public int UndoAffectedPhotoCount => CurrentHistoryIndex(_undoHistory) is var index && index >= 0
        ? _undoHistory[index].Before.Length
        : 0;

    public int RedoAffectedPhotoCount => CurrentHistoryIndex(_redoHistory) is var index && index >= 0
        ? _redoHistory[index].Before.Length
        : 0;

    public RelayCommand RestorePhotoCommand => _restorePhotoCommand ??= new(RestoreInitialPhoto,
        () => CanTravelHistory && Session.SelectedImage is { } photo && _initialPhotoStates.ContainsKey(photo.PhotoId));

    private bool CanTravelHistory => !IsDisposed && !IsBusy && !Session.IsExporting && !_isFlushingEdits;

    private int CurrentHistoryIndex(List<PhotoChange> history)
    {
        if (Session.SelectedImage is not { } photo)
        {
            return -1;
        }

        var index = history.FindLastIndex(change => change.Before.Any(state => ReferenceEquals(state.Photo, photo)));
        if (index < 0)
        {
            return -1;
        }

        var affected = history[index].Before.Select(state => state.Photo).ToHashSet();
        // A synchronized group is atomic. Undoing it must not jump past a newer
        // edit on another member and silently overwrite that later work.
        return history.Skip(index + 1).Any(change => change.Before.Any(state => affected.Contains(state.Photo)))
            ? -1
            : index;
    }

    private PhotoState CapturePhotoState(ImageItemViewModel photo,
        IEnumerable<GalleryFieldEditorViewModel>? excludeInputs = null)
    {
        var instance = photo.WatermarkInstance;
        var excluded = excludeInputs?.ToHashSet() ?? [];
        var inputs   = new Dictionary<GalleryFieldKey, GalleryFieldEditorViewModel.InputBuffer>();
        var errors   = new Dictionary<GalleryFieldKey, string>();
        if (instance is not null && _fieldEditors.TryGetValue(instance.InstanceId, out var cached) &&
            cached.Revision == instance.EditRevision)
        {
            foreach (var field in cached.Fields.Where(field => field.IsDirty && !excluded.Contains(field)))
            {
                inputs[new(field.Field.Target, field.Field.Rule.Property)] = field.CaptureInputBuffer();
                if (field.HasValidationError)
                {
                    errors[new(field.Field.Target, field.Field.Rule.Property)] = field.ValidationError;
                }
            }
        }

        return new(photo, instance, photo.Crop, instance?.Overrides ?? [], inputs, errors,
            _photoTemplates.Where(pair => ReferenceEquals(pair.Value, instance)).Select(pair => pair.Key).ToArray());
    }

    private void RecordHistory(PhotoState[] before, PhotoState[] after)
    {
        if (before.Length == 0)
        {
            return;
        }

        _undoHistory.Add(new(before, after));
        if (_undoHistory.Count > 100)
        {
            _undoHistory.RemoveAt(0);
        }

        var photos = before.Select(state => state.Photo).ToHashSet();
        _redoHistory.RemoveAll(change => change.Before.Any(state => photos.Contains(state.Photo)));
        RefreshHistoryCommands();
    }

    private void RestorePhotoState(PhotoState state)
    {
        var photo = state.Photo;
        if (!Session.Images.Contains(photo))
        {
            return;
        }

        RememberCurrentTemplate(photo);
        photo.Crop              = state.Crop;
        photo.WatermarkInstance = state.Instance;
        if (state.Instance is { } instance)
        {
            var retained  = state.Overrides.Select(edit => edit.Key).ToHashSet();
            var resets    = instance.Overrides.Where(edit => !retained.Contains(edit.Key)).Select(edit => edit.Key);
            var candidate = _instances.CaptureCandidate(instance, state.Overrides, resets);
            _instances.Commit(instance, candidate);
            ForgetFields(instance.InstanceId);
            var editors = _instances.GetFields(instance).Select(field => new GalleryFieldEditorViewModel(field,
                _instances.GetDeclaredValue(instance, field.Target, field.Rule.Property), ApplyFieldAsync,
                ResetFieldAsync,
                _localization, _logos, instance.Snapshot.Definition, _fieldFonts, _fieldFontHints)).ToList();
            foreach (var field in editors)
            {
                if (state.Inputs.TryGetValue(new(field.Field.Target, field.Field.Rule.Property), out var buffer))
                {
                    field.RestoreInputBuffer(buffer);
                }

                if (state.InputErrors.TryGetValue(new(field.Field.Target, field.Field.Rule.Property), out var error))
                {
                    field.SetValidationError(error);
                }
            }

            _fieldEditors[instance.InstanceId] = (instance.EditRevision, editors);
            RememberCurrentTemplate(photo);
            foreach (var key in state.CacheKeys)
            {
                _photoTemplates[key] = instance;
            }
        }
    }

    private void TravelHistory(List<PhotoChange> from, List<PhotoChange> to, bool undo)
    {
        var index = CurrentHistoryIndex(from);
        if (!CanTravelHistory || index < 0)
        {
            return;
        }

        CancelAutoEdits();
        var change = from[index];
        foreach (var state in undo ? change.Before : change.After)
        {
            RestorePhotoState(state);
        }

        from.RemoveAt(index);
        to.Add(change);
        RefreshAfterHistory();
    }

    private void RestoreInitialPhoto()
    {
        if (!CanTravelHistory || Session.SelectedImage is not { } photo ||
            !_initialPhotoStates.TryGetValue(photo.PhotoId, out var initial))
        {
            return;
        }

        CancelAutoEdits();
        var before = CapturePhotoState(photo);
        RestorePhotoState(initial);
        RecordHistory([before], [CapturePhotoState(photo)]);
        RefreshAfterHistory();
    }

    private void RefreshAfterHistory()
    {
        if (ActiveInstance is { } instance && Session.SelectedImage is { } photo)
        {
            var entry = LibraryEntries.FirstOrDefault(entry => (entry.TemplateId == instance.Source.TemplateId
                                                                && entry.Document.CurrentRevision.Snapshot
                                                                    .ContentHash == instance.Snapshot.ContentHash)
                                                               || _photoTemplates.TryGetValue(
                                                                   (photo.PhotoId, entry.TemplateId,
                                                                       entry.Document.CurrentRevision.Snapshot
                                                                           .ContentHash), out var cached)
                                                               && ReferenceEquals(cached, instance));
            if (entry is not null)
            {
                _suppressTemplateActivation = true;
                try
                {
                    SelectedTemplate = entry;
                }
                finally
                {
                    _suppressTemplateActivation = false;
                }
            }
        }

        SetError("");
        RefreshFields();
        ReportInputErrors(Fields);
        OnPropertyChanged(nameof(CurrentPhotoDimensions));
        RefreshCropState();
        InvalidatePreview(clearBitmap: false);
        RequestPreview(_currentSource);
        RefreshHistoryCommands();
    }

    private void RefreshHistoryCommands()
    {
        OnPropertyChanged(nameof(UndoAffectedPhotoCount));
        OnPropertyChanged(nameof(RedoAffectedPhotoCount));
        _undoCommand?.NotifyCanExecuteChanged();
        _redoCommand?.NotifyCanExecuteChanged();
        _restorePhotoCommand?.NotifyCanExecuteChanged();
    }
}
