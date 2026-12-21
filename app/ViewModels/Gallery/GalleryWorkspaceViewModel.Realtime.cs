using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    private readonly Dictionary<(string Photo, string Template, string Snapshot), GalleryWatermarkInstance>
        _photoTemplates = [];

    private CancellationTokenSource? _autoEditCancellation;
    private bool                     _suppressAutoEdits;
    private bool                     _suppressTemplateActivation;
    private bool                     _isFlushingEdits;

    public Task AutoEditWork
    {
        get;
        private set;
    } = Task.CompletedTask;

    public bool IsFlushingEdits => _isFlushingEdits;

    private static (string Photo, string Template, string Snapshot) TemplateKey(ImageItemViewModel photo,
        GalleryWatermarkInstance instance) =>
        (photo.PhotoId, instance.Source.TemplateId ?? "draft:" + instance.Source.DraftId,
            instance.Snapshot.ContentHash);

    private void RememberCurrentTemplate(ImageItemViewModel photo)
    {
        if (photo.WatermarkInstance is { } instance)
        {
            _photoTemplates[TemplateKey(photo, instance)] = instance;
        }
    }

    private void InitializePhotosFromSelection()
    {
        foreach (var photo in Session.Images)
        {
            InitializePhotoFromSelection(photo);
        }
    }

    private void InitializePhotoFromSelection(ImageItemViewModel photo)
    {
        if (IsDisposed || Session.IsExporting)
        {
            return;
        }

        if (photo.WatermarkInstance is null && SelectedTemplate is { } entry)
        {
            photo.WatermarkInstance = _instances.Apply(entry.Document, photo.PhotoId);
        }

        RememberCurrentTemplate(photo);
        if (!_initialPhotoStates.ContainsKey(photo.PhotoId))
        {
            _initialPhotoStates[photo.PhotoId] = CapturePhotoState(photo);
        }
    }

    /// <summary>
    /// Puts the selected library template on the previewed photo. An explicit choice
    /// (<paramref name="includePeers"/>) also switches the other selected photos.
    /// </summary>
    private void ActivateSelectedTemplate(bool refresh = true, bool includePeers = false)
    {
        if (IsDisposed || Session.IsExporting || Session.SelectedImage is not { } photo ||
            SelectedTemplate is not { } entry)
        {
            return;
        }

        InitializePhotoFromSelection(photo);
        var hash = entry.Document.CurrentRevision.Snapshot.ContentHash;

        bool UsesTemplate(ImageItemViewModel target) => target.WatermarkInstance is { } active
                                                        && (TemplateKey(target, active) == (target.PhotoId,
                                                                entry.TemplateId, hash)
                                                            || _photoTemplates.TryGetValue(
                                                                (target.PhotoId, entry.TemplateId, hash),
                                                                out var selected) && ReferenceEquals(selected, active));

        var targets = new[] { photo }.Concat(includePeers ? BatchPeers(photo) : [])
            .Where(target => !UsesTemplate(target)).ToArray();
        if (targets.Length == 0)
        {
            if (includePeers)
            {
                OnBatchSelectionChanged();
            }

            if (refresh)
            {
                RefreshFields();
                ReportInputErrors(Fields);
                ScheduleAutoEdits();
                RequestPreview(_currentSource);
            }

            return;
        }

        CancelAutoEdits();
        var before = targets.Select(target => CapturePhotoState(target)).ToArray();
        foreach (var target in targets)
        {
            RememberCurrentTemplate(target);
            var key = (target.PhotoId, entry.TemplateId, hash);
            if (!_photoTemplates.TryGetValue(key, out var instance))
            {
                instance             = _instances.Apply(entry.Document, target.PhotoId);
                _photoTemplates[key] = instance;
            }

            target.WatermarkInstance = instance;
        }

        RecordHistory(before, targets.Select(target => CapturePhotoState(target)).ToArray());
        if (targets.Contains(photo))
        {
            InvalidatePreview();
        }

        if (refresh)
        {
            RefreshFields();
            ReportInputErrors(Fields);
            ScheduleAutoEdits();
            RequestPreview(_currentSource);
        }

        OnBatchSelectionChanged();
    }

    private void CancelAutoEdits()
    {
        _autoEditCancellation?.Cancel();
        _autoEditCancellation = null;
    }

    private void ScheduleAutoEdits()
    {
        if (IsDisposed || _suppressAutoEdits || _isFlushingEdits || IsBusy || Session.IsExporting)
        {
            return;
        }

        CancelAutoEdits();
        if (Session.SelectedImage is not { WatermarkInstance: { } instance } photo ||
            !Fields.Any(field => field.IsDirty))
        {
            return;
        }

        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken);
        _autoEditCancellation = cancellation;
        AutoEditWork          = RunAutoEditsAsync(photo, instance, cancellation);
    }

    private async Task RunAutoEditsAsync(ImageItemViewModel photo, GalleryWatermarkInstance instance,
        CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(250, cancellation.Token);
            await CommitLiveInputsAsync(photo, instance, cancellation.Token, requireCurrent: true);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!IsDisposed && !cancellation.IsCancellationRequested)
            {
                SetExecutionError("Gallery.LiveEdit", exception.Message, exception);
            }
        }
        finally
        {
            if (ReferenceEquals(_autoEditCancellation, cancellation))
            {
                _autoEditCancellation = null;
            }

            cancellation.Dispose();
        }
    }

    /// <summary>Validates and publishes complete values while leaving partial input in its editor.</summary>
    private async Task<bool> CommitLiveInputsAsync(ImageItemViewModel photo, GalleryWatermarkInstance instance,
        CancellationToken cancellationToken, bool requireCurrent)
    {
        if (IsDisposed || !Session.Images.Contains(photo) || !ReferenceEquals(photo.WatermarkInstance, instance))
        {
            return false;
        }

        if (requireCurrent && !ReferenceEquals(Session.SelectedImage, photo))
        {
            return false;
        }

        if (!_fieldEditors.TryGetValue(instance.InstanceId, out var cached) || cached.Revision != instance.EditRevision)
        {
            return true;
        }

        var dirty = cached.Fields.Where(field => field.IsDirty).ToArray();
        if (dirty.Length == 0)
        {
            return true;
        }

        var edits    = new List<GalleryFieldOverride>();
        var accepted = new List<GalleryFieldEditorViewModel>();
        foreach (var field in dirty)
        {
            try
            {
                var edit = field.Capture();
                // Validate this field's declared constraints independently so an
                // unfinished neighbour cannot prevent other valid edits.
                _instances.CaptureCandidate(instance, [edit]);
                edits.Add(edit);
                accepted.Add(field);
                field.SetValidationError("");
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
                                                  or JsonException)
            {
                field.SetValidationError(exception.Message);
            }
        }

        if (edits.Count == 0)
        {
            ReportInputErrors(dirty);
            return false;
        }

        var before    = CapturePhotoState(photo, accepted);
        var revision  = instance.EditRevision;
        var version   = photo.Version;
        var crop      = photo.Crop;
        var context   = _contextRevision;
        var revisions = accepted.Select(field => (Field: field, Revision: field.InputRevision)).ToArray();
        try
        {
            var candidate = _instances.CaptureCandidate(instance, edits);
            var input     = Input(photo, candidate.Materialized.Snapshot, CapturePpi());
            await _renderer.ValidateAsync(input, cancellationToken);
            var peers = await PreparePeerEditsAsync(photo, edits, [], cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (IsDisposed || !Session.Images.Contains(photo) || photo.Version != version || context != _contextRevision
                || !ReferenceEquals(photo.WatermarkInstance, instance) || instance.EditRevision != revision
                || !Equals(photo.Crop, crop)
                || requireCurrent && !ReferenceEquals(Session.SelectedImage, photo)
                || !Equals(Session.CaptureMetadataOverride(photo), input.MetadataOverride)
                || revisions.Any(item => item.Field.InputRevision != item.Revision))
            {
                return false;
            }

            CommitWithPeers(photo, instance, candidate, before, peers, () =>
            {
                _suppressAutoEdits = true;
                try
                {
                    foreach (var field in accepted)
                    {
                        field.AcceptCommittedValue(_instances.GetDeclaredValue(instance, field.Field.Target,
                            field.Field.Rule.Property));
                    }
                }
                finally
                {
                    _suppressAutoEdits = false;
                }

                _fieldEditors[instance.InstanceId] = (instance.EditRevision, cached.Fields);
            });
            if (ReferenceEquals(Session.SelectedImage, photo))
            {
                InvalidatePreview(clearBitmap: false);
                RequestPreview(_currentSource);
            }

            ReportInputErrors(cached.Fields);
            OnPropertyChanged(nameof(HasPendingInputs));
            OnPropertyChanged(nameof(HasClosePendingInputs));
            RefreshCommands();
            return !cached.Fields.Any(field => field.IsDirty);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception)
        {
            if (IsDisposed || cancellationToken.IsCancellationRequested ||
                !ReferenceEquals(photo.WatermarkInstance, instance)
                || requireCurrent && !ReferenceEquals(Session.SelectedImage, photo)
                || revisions.Any(item => item.Field.InputRevision != item.Revision))
            {
                return false;
            }

            foreach (var field in accepted)
            {
                field.SetValidationError(exception.Message);
            }

            SetValidationError("Gallery.Input", exception.Message, exception: exception);
            return false;
        }
    }

    private void ReportInputErrors(IEnumerable<GalleryFieldEditorViewModel> fields)
    {
        var distinct = fields
            .Where(field => field.HasValidationError)
            .Select(field => field.ValidationError)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        SetValidationError(
            "Gallery.Input",
            string.Join(Environment.NewLine, distinct),
            details: distinct.Length > 1 ? distinct : null);
    }

    public Task<bool> FlushPendingEditsAsync() =>
        FlushPendingEditsAsync(Session.SelectedImage is { } photo ? [photo] : []);

    private async Task<bool> FlushPendingEditsAsync(IReadOnlyList<ImageItemViewModel> photos)
    {
        if (IsDisposed || _isFlushingEdits)
        {
            return false;
        }

        CancelAutoEdits();
        var contexts = photos.Select(photo => (Photo: photo, Instance: photo.WatermarkInstance,
            photo.Version, Crop: photo.Crop, Metadata: Session.CaptureMetadataOverride(photo))).ToArray();
        _isFlushingEdits = true;
        OnPropertyChanged(nameof(IsFlushingEdits));
        RefreshCommands();
        try
        {
            foreach (var context in contexts)
            {
                if (context.Instance is not { } instance
                    || !await CommitLiveInputsAsync(context.Photo, instance, LifetimeToken, requireCurrent: false))
                {
                    return false;
                }
            }

            return contexts.All(context => Session.Images.Contains(context.Photo) &&
                                           context.Photo.Version == context.Version
                                           && ReferenceEquals(context.Photo.WatermarkInstance, context.Instance)
                                           && Equals(context.Photo.Crop, context.Crop)
                                           && Equals(Session.CaptureMetadataOverride(context.Photo), context.Metadata)
                                           && (!_fieldEditors.TryGetValue(context.Instance!.InstanceId,
                                               out var cached) || !cached.Fields.Any(field => field.IsDirty)));
        }
        finally
        {
            _isFlushingEdits = false;
            OnPropertyChanged(nameof(IsFlushingEdits));
            RefreshCommands();
            ScheduleAutoEdits();
        }
    }

    private void PrunePhotoState()
    {
        if (Session.SelectedImage is { } selected && !Session.Images.Contains(selected))
        {
            CancelAutoEdits();
        }

        var ids = Session.Images.Select(photo => photo.PhotoId).ToHashSet(StringComparer.Ordinal);
        foreach (var key in _photoTemplates.Keys.Where(key => !ids.Contains(key.Photo)).ToArray())
        {
            _photoTemplates.Remove(key);
        }

        foreach (var id in _initialPhotoStates.Keys.Where(id => !ids.Contains(id)).ToArray())
        {
            _initialPhotoStates.Remove(id);
        }

        _undoHistory.RemoveAll(change => change.Before.Any(state => !ids.Contains(state.Photo.PhotoId)));
        _redoHistory.RemoveAll(change => change.Before.Any(state => !ids.Contains(state.Photo.PhotoId)));
        var instances = _photoTemplates.Values.Select(instance => instance.InstanceId)
            .Concat(Session.Images.Where(photo => photo.WatermarkInstance is not null)
                .Select(photo => photo.WatermarkInstance!.InstanceId)).ToHashSet();
        foreach (var id in _fieldEditors.Keys.Where(id => !instances.Contains(id)).ToArray())
        {
            _fieldEditors.Remove(id);
        }
    }
}
