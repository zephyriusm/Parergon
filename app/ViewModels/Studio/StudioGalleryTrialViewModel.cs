using System.ComponentModel;
using System.Text.Json;
using Parergon.App.Models.Images;
using Parergon.App.Models.Templates.Documents;
using Parergon.App.Models.Templates.Gallery;
using Parergon.App.Models.Templates.Studio;
using Parergon.App.Services.Fonts;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Logos;
using Parergon.App.Services.Templates.Gallery;
using Parergon.App.ViewModels.Gallery;
using Parergon.App.ViewModels.Shell;

namespace Parergon.App.ViewModels.Studio;

/// <summary>
/// Studio's Gallery view: the draft as a Gallery user will meet it, built from the same field editors and
/// object cards as Gallery. Edits here are a trial on a private instance — they change the preview, never the
/// template — and start over whenever the template itself changes.
/// </summary>
public sealed class StudioGalleryTrialViewModel : ViewModelBase, IDisposable
{
    private const    string                                     TrialPhotoId = "studio-gallery-trial";
    private readonly GalleryInstanceService                     _instances;
    private readonly ILocalizationService                       _localization;
    private readonly LogoRegistry?                              _logos;
    private readonly FontRegistry?                              _fonts;
    private readonly IFontFallbackHintService?                  _fontHints;
    private readonly ImageMetadata?                             _metadata;
    private readonly Action                                     _changed;
    private readonly GalleryWatermarkInstance                   _instance;
    private          IReadOnlyList<GalleryFieldEditorViewModel> _fields = [];
    private          CancellationTokenSource?                   _commitDelay;
    private          bool                                       _disposed;

    internal StudioGalleryTrialViewModel(GalleryInstanceService instances, StudioDraft draft,
        ILocalizationService localization,
        LogoRegistry? logos, FontRegistry? fonts, IFontFallbackHintService? fontHints, ImageMetadata? metadata,
        Action changed)
    {
        _instances    = instances;
        _localization = localization;
        _logos        = logos;
        _fonts        = fonts;
        _fontHints    = fontHints;
        _metadata     = metadata;
        _changed      = changed;
        _instance     = instances.ApplyDraft(instances.CaptureDraft(draft), TrialPhotoId);
        Rebuild();
    }

    public IReadOnlyList<GalleryObjectCardGroupViewModel> Groups
    {
        get;
        private set;
    } = [];

    public bool IsEmpty => Groups.Count == 0;

    /// <summary>Whether anything was tried; the preview then shows the trial instead of the template.</summary>
    public bool HasTrialEdits
    {
        get;
        private set;
    }

    /// <summary>The design with the trial applied, for the preview.</summary>
    public TemplateSnapshot? TrialSnapshot => HasTrialEdits ? _instances.Materialize(_instance).Snapshot : null;

    /// <summary>Where the last trial value was refused, if anywhere.</summary>
    public string Error
    {
        get;
        private set;
    } = "";

    public bool HasError => Error.Length != 0;

    /// <summary>Drops every trial edit.</summary>
    public void ResetAll()
    {
        var keys = _fields.Select(field => new GalleryFieldKey(field.Field.Target, field.Field.Rule.Property))
            .ToArray();
        Commit(_instances.CaptureCandidate(_instance, [], keys));
        Rebuild();
    }

    private void Rebuild()
    {
        DisposeFields();
        var definition = _instance.Snapshot.Definition;
        _fields =
        [
            .. _instances.GetFields(_instance).Select(field => new GalleryFieldEditorViewModel(field,
                _instances.GetDeclaredValue(_instance, field.Target, field.Rule.Property), _ => CommitDirtyAsync(),
                ResetAsync,
                _localization, _logos, definition, _fonts, _fontHints))
        ];
        foreach (var field in _fields)
        {
            field.PropertyChanged += OnFieldChanged;
        }

        GalleryObjectCardViewModel Card(IReadOnlyList<GalleryFieldEditorViewModel> fields, CapabilityTarget target,
            IReadOnlyList<GalleryObjectCardViewModel>? rows = null) => new(fields, _fields, definition, _fonts,
            _localization,
            resetAppearance: ResetAsync, canResetAppearance: () => true, metadata: _metadata, target: target,
            rows: rows);

        Groups = GalleryObjectCardBuilder.Build(_fields, definition, Card);
        if (Groups.SelectMany(group => group.Cards).FirstOrDefault() is { } first)
        {
            first.IsExpanded = true;
        }

        OnPropertyChanged(nameof(Groups));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GalleryFieldEditorViewModel.IsDirty) &&
            e.PropertyName != nameof(GalleryFieldEditorViewModel.InputRevision))
        {
            return;
        }

        // Like Gallery: a short pause after the last change publishes the trial.
        _commitDelay?.Cancel();
        var delay = _commitDelay = new CancellationTokenSource();
        _ = Task.Delay(250, delay.Token).ContinueWith(_ =>
            {
                if (!delay.IsCancellationRequested && !_disposed)
                {
                    _ = CommitDirtyAsync();
                }
            },
            CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion,
            TaskSchedulerExtensions.FromCurrentSynchronizationContextOrDefault());
    }

    /// <summary>Applies every changed field that validates; a refused one shows its error and keeps its input.</summary>
    internal Task CommitDirtyAsync()
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        var edits = new List<GalleryFieldOverride>();
        foreach (var field in _fields.Where(field => field.IsDirty))
        {
            try
            {
                var edit = field.Capture();
                _instances.CaptureCandidate(_instance, [edit]);
                edits.Add(edit);
                field.SetValidationError("");
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException
                                                  or JsonException)
            {
                field.SetValidationError(exception.Message);
            }
        }

        if (edits.Count != 0)
        {
            Commit(_instances.CaptureCandidate(_instance, edits));
        }
        else if (HasError && !_fields.Any(field => field.IsDirty || field.HasValidationError))
        {
            Error = "";
            OnPropertyChanged(nameof(Error));
            OnPropertyChanged(nameof(HasError));
        }

        return Task.CompletedTask;
    }

    private Task ResetAsync(GalleryFieldEditorViewModel field) => ResetAsync([field]);

    private Task ResetAsync(IReadOnlyList<GalleryFieldEditorViewModel> fields)
    {
        Commit(_instances.CaptureCandidate(_instance, [],
            [.. fields.Select(field => new GalleryFieldKey(field.Field.Target, field.Field.Rule.Property))]));
        Rebuild();
        return Task.CompletedTask;
    }

    private void Commit(GalleryInstanceCandidate candidate)
    {
        try
        {
            _instances.Commit(_instance, candidate);
            HasTrialEdits = _instance.Overrides.Length != 0;
            Error         = "";
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or JsonException)
        {
            Error = exception.Message;
        }

        OnPropertyChanged(nameof(HasTrialEdits));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
        _changed();
    }

    private void DisposeFields()
    {
        foreach (var field in _fields)
        {
            field.PropertyChanged -= OnFieldChanged;
        }

        foreach (var card in Groups.SelectMany(group => group.Cards))
        {
            card.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _commitDelay?.Cancel();
        DisposeFields();
    }
}

internal static class TaskSchedulerExtensions
{
    internal static TaskScheduler FromCurrentSynchronizationContextOrDefault() =>
        SynchronizationContext.Current is null
            ? TaskScheduler.Default
            : TaskScheduler.FromCurrentSynchronizationContext();
}
