using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Services.Fonts;

namespace Parergon.App.ViewModels.Gallery;

public sealed partial class GalleryWorkspaceViewModel
{
    private FontRegistry?             _fieldFonts;
    private IFontFallbackHintService? _fieldFontHints;

    private void InitializeInstanceEditing(FontRegistry? fonts, IFontFallbackHintService? fontHints)
    {
        _fieldFonts     = fonts;
        _fieldFontHints = fontHints;
    }

    private bool CanEditInstanceFields => !IsDisposed && !IsBusy && !Session.IsExporting && ActiveInstance is not null;

    private void RefreshInstanceEditingState() => OnPropertyChanged(nameof(HasClosePendingInputs));

    private async Task ApplyBufferedFieldsAsync(GalleryFieldEditorViewModel field)
    {
        if (!CanEditInstanceFields || !Fields.Contains(field))
        {
            return;
        }

        try
        {
            var changed = Fields.Where(editor => editor.IsDirty).ToArray();
            if (changed.Length == 0)
            {
                return;
            }

            await CommitFieldChangesAsync(changed.Select(editor => editor.Capture()).ToArray(), [], changed);
        }
        catch (Exception exception)
        {
            if (!IsDisposed)
            {
                SetExecutionError("Gallery.Editing", exception.Message, exception);
            }
        }
    }

    private Task ResetSingleFieldAsync(GalleryFieldEditorViewModel field) =>
        !Fields.Contains(field) ? Task.CompletedTask : ResetFieldsAsync([field]);

    private Task ResetFieldsAsync(IReadOnlyList<GalleryFieldEditorViewModel> fields)
    {
        if (!CanEditInstanceFields || fields.Count == 0)
        {
            return Task.CompletedTask;
        }

        return CommitFieldChangesAsync([],
            fields.Select(editor => new GalleryFieldKey(editor.Field.Target, editor.Field.Rule.Property)).ToArray(),
            fields);
    }

    private async Task CommitFieldChangesAsync(IReadOnlyList<GalleryFieldOverride> edits,
        IReadOnlyList<GalleryFieldKey> resets,
        IReadOnlyList<GalleryFieldEditorViewModel> affected)
    {
        if (!CanEditInstanceFields || Session.SelectedImage is not { WatermarkInstance: { } instance } photo)
        {
            return;
        }

        CancelAutoEdits();
        // Reset also discards the visible buffers, so undo must restore them.
        // Applying inputs keeps its existing history of the previously committed value.
        var before         = CapturePhotoState(photo, resets.Count == 0 ? affected : null);
        var context        = _contextRevision;
        var version        = photo.Version;
        var crop           = photo.Crop;
        var editors        = Fields.ToArray();
        var inputRevisions = affected.Select(editor => (Editor: editor, Revision: editor.InputRevision)).ToArray();
        var keys = affected.Select(editor => new GalleryFieldKey(editor.Field.Target, editor.Field.Rule.Property))
            .ToHashSet();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken);
        SetBusy(true);
        try
        {
            var candidate = _instances.CaptureCandidate(instance, edits, resets);
            var input     = Input(photo, candidate.Materialized.Snapshot, CapturePpi());
            await _renderer.ValidateAsync(input, cancellation.Token);
            var peers = await PreparePeerEditsAsync(photo, edits, resets, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (IsDisposed || context != _contextRevision || !Session.Images.Contains(photo) || photo.Version != version
                || !ReferenceEquals(photo.WatermarkInstance, instance) || !Equals(photo.Crop, crop) ||
                !Equals(Session.CaptureMetadataOverride(photo), input.MetadataOverride)
                || inputRevisions.Any(item => item.Editor.InputRevision != item.Revision))
            {
                throw new InvalidOperationException(Text("Gallery_StaleOperation",
                    "The captured photos or inputs changed. Try again."));
            }

            var retained = editors.Where(editor => !keys.Contains(new(editor.Field.Target, editor.Field.Rule.Property)))
                .ToDictionary(editor => new GalleryFieldKey(editor.Field.Target, editor.Field.Rule.Property),
                    editor => editor.CaptureInputBuffer());
            var current = ReferenceEquals(Session.SelectedImage, photo);
            CommitWithPeers(photo, instance, candidate, before, peers, () =>
            {
                ForgetFields(instance.InstanceId);
                if (current)
                {
                    RefreshFields();
                }
                else
                {
                    _fieldEditors[instance.InstanceId] = (instance.EditRevision, _instances.GetFields(instance)
                        .Select(field =>
                            new GalleryFieldEditorViewModel(field,
                                _instances.GetDeclaredValue(instance, field.Target, field.Rule.Property),
                                ApplyFieldAsync, ResetFieldAsync, _localization, _logos, instance.Snapshot.Definition,
                                _fieldFonts, _fieldFontHints)).ToList());
                }

                foreach (var editor in _fieldEditors[instance.InstanceId].Fields)
                {
                    if (retained.TryGetValue(new(editor.Field.Target, editor.Field.Rule.Property), out var buffer))
                    {
                        editor.RestoreInputBuffer(buffer);
                    }
                }
            });
            SetError("");
            RefreshInstanceEditingState();
            if (current)
            {
                InvalidatePreview();
                RequestPreview(_currentSource);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!IsDisposed)
            {
                SetExecutionError("Gallery.Editing", exception.Message, exception);
            }
        }
        finally
        {
            SetBusy(false);
            RefreshInstanceEditingState();
        }
    }
}
