using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Localization;
using Parergon.App.Services.Templates;

namespace Parergon.App.ViewModels;

/// <summary>
/// Owns the two-level catalog and its interaction state. Editing and disk state
/// remain in MainViewModel and UserTemplateService respectively.
/// </summary>
public sealed partial class TemplateBrowserViewModel : ObservableObject, IDisposable {
    private readonly MainViewModel _host;
    private readonly TemplateLoader _loader;
    private readonly UserTemplateService? _service;
    private readonly ILocalizationService _localization;
    private readonly string _templatesDirectory;
    private readonly TemplateThumbnailService? _thumbnailService;
    private readonly TemplateThumbnailRequestFactory? _thumbnailFactory;
    private readonly TemplateExitPreferences _exitPreferences;
    private bool _initialized;
    private bool _disposed;
    private DialogAction _dialogAction;
    private TemplateBrowserEntryViewModel? _dialogEntry;
    private string? _saveAsSourceId;

    public TemplateBrowserViewModel(
        MainViewModel host,
        TemplateLoader loader,
        UserTemplateService? service,
        ILocalizationService localization,
        string? templatesDirectory = null,
        TemplateThumbnailService? thumbnailService = null,
        TemplateThumbnailRequestFactory? thumbnailFactory = null,
        TemplateExitPreferences? exitPreferences = null) {
        _host = host;
        _loader = loader;
        _service = service;
        _localization = localization;
        _thumbnailService = thumbnailService;
        _thumbnailFactory = thumbnailFactory;
        _exitPreferences = exitPreferences ?? new TemplateExitPreferences(preferencePath: null);
        _templatesDirectory = templatesDirectory ?? Path.Combine(AppContext.BaseDirectory, "fixtures", "legacy_templates");
        SaveAsCommand = new RelayCommand(BeginSaveAs, () => CanInteract && CanManageTemplateLibrary && HasActiveTemplate && _service is not null);
        SaveCommand = new AsyncRelayCommand(SaveAsync, () => CanInteract && CanManageTemplateLibrary && IsActiveUserTemplate && HasUnsavedChanges && _service is not null);
        RestoreCommand = new RelayCommand(() => _host.RestoreSavedTemplateCommand.Execute(null),
            () => CanInteract && HasUnsavedChanges);
        ConfirmCommand = new AsyncRelayCommand(ConfirmAsync, () => IsDialogOpen && !IsBusy);
        CancelCommand = new RelayCommand(CloseDialog, () => IsDialogOpen && !IsBusy);
    }

    public ObservableCollection<TemplateBrowserGroupViewModel> Groups { get; } = [];

    public void RefreshThumbnails() {
        foreach (var group in Groups) {
            group.Preset?.RefreshThumbnail();
            foreach (var entry in group.Children) {
                entry.RefreshThumbnail();
            }
        }
    }
    public event Action? CloseConfirmed;
    public RelayCommand SaveAsCommand { get; }
    public AsyncRelayCommand SaveCommand { get; }
    public RelayCommand RestoreCommand { get; }
    public AsyncRelayCommand ConfirmCommand { get; }
    public RelayCommand CancelCommand { get; }
    public bool CanInteract => !_disposed && !IsBusy && !IsDialogOpen;
    public bool CanManageTemplateLibrary => _host.CanManageTemplateLibrary;
    public bool HasActiveTemplate => _host.ActiveTemplateEntryId is not null;
    public string CurrentName => _host.ActiveTemplateName;
    public bool HasUnsavedChanges => _host.HasUnsavedTemplateChanges;
    public bool IsActiveUserTemplate => HasActiveTemplate && _host.ActiveTemplateEntryId != _host.ActivePresetId;

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }
    [ObservableProperty]
    public partial bool IsDialogOpen { get; private set; }
    [ObservableProperty]
    public partial string ErrorMessage { get; private set; } = string.Empty;
    [ObservableProperty]
    public partial string NotificationMessage { get; private set; } = string.Empty;
    [ObservableProperty]
    public partial string DialogTitle { get; private set; } = string.Empty;
    [ObservableProperty]
    public partial string DialogMessage { get; private set; } = string.Empty;
    [ObservableProperty]
    public partial string DialogError { get; private set; } = string.Empty;
    [ObservableProperty]
    public partial bool IsNameInputVisible { get; private set; }
    [ObservableProperty]
    public partial bool IsExitReminderOptionVisible { get; private set; }
    [ObservableProperty]
    public partial bool DoNotRemindOnExit { get; set; }
    [ObservableProperty]
    public partial string NameInput { get; set; } = string.Empty;
    [ObservableProperty]
    public partial string ConfirmLabel { get; private set; } = string.Empty;
    [ObservableProperty]
    public partial string CancelLabel { get; private set; } = string.Empty;

    public bool HasError => ErrorMessage.Length != 0;
    public bool HasNotification => NotificationMessage.Length != 0;
    public bool HasDialogError => DialogError.Length != 0;

    partial void OnIsBusyChanged(bool value) => RefreshCommands();
    partial void OnIsDialogOpenChanged(bool value) => RefreshCommands();
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnNotificationMessageChanged(string value) => OnPropertyChanged(nameof(HasNotification));
    partial void OnDialogErrorChanged(string value) => OnPropertyChanged(nameof(HasDialogError));

    public async Task InitializeAsync(CancellationToken cancellationToken = default) {
        if (_initialized || IsBusy || _disposed) {
            return;
        }
        IsBusy = true;
        var errors = new List<string>();
        try {
            var presets = new List<TemplateLoadResult>();
            try {
                foreach (var path in Directory.GetDirectories(_templatesDirectory).Order(StringComparer.Ordinal)) {
                    cancellationToken.ThrowIfCancellationRequested();
                    var file = Path.Combine(path, "template.json");
                    if (!File.Exists(file)) {
                        continue;
                    }
                    try {
                        presets.Add(_loader.LoadWithCapabilities(file));
                    }
                    catch (TemplateLoadException exception) {
                        errors.Add($"{Path.GetFileName(path)}: {exception.Message}");
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
                errors.Add(exception.Message);
            }

            DisposeEntries();
            Groups.Clear();
            foreach (var preset in presets.OrderBy(result => PresetOrder(result.Template.Id)).ThenBy(result => result.Template.Id, StringComparer.Ordinal)) {
                if (Groups.Any(group => group.PresetId == preset.Template.Id)) {
                    errors.Add($"Duplicate preset ID: {preset.Template.Id}");
                    continue;
                }
                Groups.Add(new TemplateBrowserGroupViewModel(
                    preset.Template.Id, preset.Template.Name,
                    new TemplateBrowserEntryViewModel(this, _localization, preset, null,
                        _thumbnailService, _thumbnailFactory), _localization));
            }
            if (_service is not null) {
                try {
                    var results = await _service.LoadAllAsync(cancellationToken);
                    if (_disposed) {
                        return;
                    }
                    foreach (var result in results) {
                        if (result.Document is { } document) {
                            UpsertDocument(document, expand: false);
                        }
                        else {
                            errors.Add($"{Path.GetFileName(result.FilePath)}: {result.Error?.Message}");
                        }
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
                    errors.Add(exception.Message);
                }
            }
            if (_host.ActiveTemplateEntryId is null && _host.CanManageTemplateLibrary) {
                var first = Groups.Select(group => group.Preset).FirstOrDefault(entry => entry is not null)
                    ?? Groups.SelectMany(group => group.Children).FirstOrDefault();
                if (first is not null) {
                    Activate(first);
                    if (first.IsUserTemplate) {
                        Groups.Single(group => group.PresetId == first.UserDocument!.PresetId).IsExpanded = true;
                    }
                }
                else {
                    _host.SetTemplateLoadFailure();
                    errors.Add(Text("Template_NoPresets", "No presets are available."));
                }
            }
            _initialized = true;
            ErrorMessage = errors.Count == 0 ? string.Empty
                : Format("Template_LoadErrors", "Some templates could not be loaded: {0}", string.Join("\n", errors));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
            // A canceled initialization can be retried without touching drafts.
        }
        finally {
            IsBusy = false;
            RefreshState();
        }
    }

    internal void SelectEntry(TemplateBrowserEntryViewModel entry) {
        if (!CanInteract) {
            return;
        }
        try {
            Activate(entry);
            NotificationMessage = string.Empty;
        }
        catch (Exception exception) {
            ErrorMessage = Format("Template_OperationFailed", "Template operation failed: {0}", exception.Message);
        }
        RefreshState();
    }

    private void Activate(TemplateBrowserEntryViewModel entry) {
        if (entry.UserDocument is { } document) {
            _host.SetActiveUserTemplate(document);
        }
        else if (entry.Preset is { } preset) {
            _host.SetActiveTemplate(preset.Template, preset.Capabilities);
        }
    }

    private void BeginSaveAs() {
        _saveAsSourceId = _host.ActiveTemplateEntryId;
        var name = Format("Template_NewName", "{0} copy", CurrentName);
        OpenDialog(DialogAction.SaveAs, null, name.Length > UserTemplateSerializer.MaximumNameLength
            ? name[..UserTemplateSerializer.MaximumNameLength] : name);
    }

    internal void BeginRename(TemplateBrowserEntryViewModel entry) {
        if (CanInteract && CanManageTemplateLibrary && entry.IsUserTemplate) {
            OpenDialog(DialogAction.Rename, entry, entry.Name);
        }
    }

    internal void BeginDelete(TemplateBrowserEntryViewModel entry) {
        if (CanInteract && CanManageTemplateLibrary && entry.IsUserTemplate) {
            OpenDialog(DialogAction.Delete, entry, string.Empty);
        }
    }

    private void OpenDialog(DialogAction action, TemplateBrowserEntryViewModel? entry, string name) {
        _dialogAction = action;
        _dialogEntry = entry;
        NameInput = name;
        DoNotRemindOnExit = false;
        DialogError = string.Empty;
        RefreshDialogText();
        IsDialogOpen = true;
    }

    private void CloseDialog() {
        IsDialogOpen = false;
        _dialogAction = DialogAction.None;
        _dialogEntry = null;
        _saveAsSourceId = null;
        IsExitReminderOptionVisible = false;
        DoNotRemindOnExit = false;
        DialogError = string.Empty;
    }

    private async Task ConfirmAsync(CancellationToken cancellationToken) {
        if (_dialogAction == DialogAction.Close) {
            if (DoNotRemindOnExit) {
                try {
                    _exitPreferences.SetSuppressUnsavedChangesConfirmation(true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
                    DialogError = Format("Template_ExitPreferenceSaveFailed",
                        "Unable to save the exit reminder preference: {0}", exception.Message);
                    return;
                }
            }
            CloseDialog();
            CloseConfirmed?.Invoke();
            return;
        }
        if (IsNameInputVisible && !IsValidName(NameInput)) {
            DialogError = Text("Template_InvalidName", "Enter a name of 1–80 characters without control characters.");
            return;
        }
        if (_dialogAction == DialogAction.SaveAs && _saveAsSourceId != _host.ActiveTemplateEntryId) {
            DialogError = Text("Template_SelectionChanged", "The selected template changed. Close this dialog and try again.");
            return;
        }
        IsBusy = true;
        DialogError = string.Empty;
        ErrorMessage = string.Empty;
        NotificationMessage = string.Empty;
        try {
            switch (_dialogAction) {
                case DialogAction.SaveAs:
                    UpsertDocument(await _host.SaveActiveTemplateAsAsync(NameInput.Trim(), cancellationToken), expand: true);
                    NotificationMessage = Text("Template_Saved", "Template saved.");
                    break;
                case DialogAction.Rename when _dialogEntry?.UserDocument is { } document:
                    UpsertDocument(await _host.RenameUserTemplateAsync(document, NameInput.Trim(), cancellationToken), expand: false);
                    NotificationMessage = Text("Template_Renamed", "Template renamed.");
                    break;
                case DialogAction.Delete when _dialogEntry?.UserDocument is { } document:
                    var group = Groups.Single(item => item.PresetId == document.PresetId);
                    await _host.DeleteUserTemplateAsync(document.Id, cancellationToken);
                    group.Children.Remove(_dialogEntry);
                    _dialogEntry.Dispose();
                    if (_host.ActiveTemplateEntryId is null && _host.CanManageTemplateLibrary) {
                        var fallback = group.Preset ?? Groups.Select(item => item.Preset).FirstOrDefault(item => item is not null)
                            ?? Groups.SelectMany(item => item.Children).FirstOrDefault();
                        if (fallback is not null) {
                            Activate(fallback);
                        }
                    }
                    if (!group.HasPreset && !group.HasChildren) {
                        Groups.Remove(group);
                    }
                    NotificationMessage = Text("Template_Deleted", "Template deleted.");
                    break;
            }
            CloseDialog();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
        }
        catch (Exception exception) {
            DialogError = Format("Template_OperationFailed", "Template operation failed: {0}", exception.Message);
        }
        finally {
            IsBusy = false;
            RefreshState();
        }
    }

    private async Task SaveAsync(CancellationToken cancellationToken) {
        IsBusy = true;
        ErrorMessage = string.Empty;
        NotificationMessage = string.Empty;
        try {
            UpsertDocument(await _host.SaveActiveTemplateAsync(cancellationToken), expand: false);
            NotificationMessage = Text("Template_Saved", "Template saved.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
        }
        catch (Exception exception) {
            ErrorMessage = Format("Template_SaveFailed", "Unable to save template: {0}", exception.Message);
        }
        finally {
            IsBusy = false;
            RefreshState();
        }
    }

    private void UpsertDocument(UserTemplateDocument document, bool expand) {
        var group = Groups.FirstOrDefault(item => item.PresetId == document.PresetId);
        if (group is null) {
            group = new TemplateBrowserGroupViewModel(document.PresetId, document.BaseTemplateSnapshot.Name, null, _localization);
            Groups.Add(group);
        }
        var entry = group.Children.FirstOrDefault(item => item.Id == document.Id);
        if (entry is null) {
            group.Children.Add(new TemplateBrowserEntryViewModel(this, _localization, null, document,
                _thumbnailService, _thumbnailFactory));
        }
        else {
            entry.UpdateDocument(document);
        }
        if (expand) {
            group.IsExpanded = true;
        }
    }

    public bool RequestClose() {
        if (IsBusy) {
            ErrorMessage = Text("Template_BusyClose", "Please wait for the template operation to finish before closing.");
            return false;
        }
        if (IsDialogOpen) {
            return false;
        }
        if (!_host.HasAnyUnsavedTemplateChanges || _exitPreferences.SuppressUnsavedChangesConfirmation) {
            return true;
        }
        OpenDialog(DialogAction.Close, null, string.Empty);
        return false;
    }

    public void RefreshState() {
        foreach (var group in Groups) {
            if (group.Preset is { } preset) {
                RefreshEntry(preset);
            }
            foreach (var child in group.Children) {
                RefreshEntry(child);
            }
            group.RefreshState();
        }
        OnPropertyChanged(nameof(CurrentName));
        OnPropertyChanged(nameof(HasActiveTemplate));
        OnPropertyChanged(nameof(HasUnsavedChanges));
        OnPropertyChanged(nameof(IsActiveUserTemplate));
        RefreshCommands();
    }

    private void RefreshEntry(TemplateBrowserEntryViewModel entry) {
        entry.IsSelected = entry.Id == _host.ActiveTemplateEntryId;
        entry.IsDirty = _host.IsTemplateEntryDirty(entry.Id);
    }

    private void RefreshCommands() {
        SaveAsCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        RestoreCommand.NotifyCanExecuteChanged();
        ConfirmCommand.NotifyCanExecuteChanged();
        CancelCommand.NotifyCanExecuteChanged();
        foreach (var group in Groups) {
            group.Preset?.RefreshCommands();
            foreach (var entry in group.Children) {
                entry.RefreshCommands();
            }
        }
        OnPropertyChanged(nameof(CanInteract));
        OnPropertyChanged(nameof(CanManageTemplateLibrary));
    }

    public void RefreshLocalization() {
        foreach (var group in Groups) {
            group.RefreshLocalization();
        }
        RefreshDialogText();
        RefreshState();
    }

    private void RefreshDialogText() {
        IsNameInputVisible = _dialogAction is DialogAction.SaveAs or DialogAction.Rename;
        IsExitReminderOptionVisible = _dialogAction == DialogAction.Close;
        CancelLabel = _dialogAction == DialogAction.Close
            ? Text("Template_ContinueEditing", "Continue editing") : Text("Template_Cancel", "Cancel");
        (DialogTitle, DialogMessage, ConfirmLabel) = _dialogAction switch {
            DialogAction.SaveAs => (
                Text("Template_SaveAsTitle", "Save as child template"),
                Text("Template_SaveAsMessage", "Save the current configuration under its original preset."),
                Text("Template_ConfirmSave", "Save")),
            DialogAction.Rename => (
                Text("Template_RenameTitle", "Rename template"),
                Text("Template_RenameMessage", "Changes to the name will not affect your draft."),
                Text("Template_ConfirmRename", "Rename")),
            DialogAction.Delete => (
                Text("Template_DeleteTitle", "Delete template"),
                Format("Template_DeleteMessage", "Delete “{0}”? Its saved file and unsaved edits will be removed.", _dialogEntry?.Name),
                Text("Template_ConfirmDelete", "Delete")),
            DialogAction.Close => (
                Text("Template_CloseTitle", "Unsaved template changes"),
                Format("Template_CloseMessage", "These templates have unsaved changes:\n{0}\nReturn to editing to save them, or discard them and exit.",
                    string.Join("\n", _host.UnsavedTemplateNames.Select(name => $"• {name}"))),
                Text("Template_DiscardExit", "Discard and exit")),
            _ => (string.Empty, string.Empty, string.Empty),
        };
    }

    private string Text(string key, string fallback) => _localization.Get(key, fallback);
    private string Format(string key, string fallback, object? value) => string.Format(_localization.Culture, Text(key, fallback), value);
    private static bool IsValidName(string name) => !string.IsNullOrWhiteSpace(name)
        && name.Trim().Length <= UserTemplateSerializer.MaximumNameLength && !name.Any(char.IsControl);
    // Lower values appear first; gaps leave room to insert future presets.
    private static int PresetOrder(string id) => id switch {
        "classic-camera" => 1000,
        "impression-frame" => 2000,
        "bury-frame" => 3000,
        "card-frame" => 4000,
        "overlay-frame" => 5000,
        "minimal" => 6000,
        _ => int.MaxValue,
    };

    public void Dispose() {
        _disposed = true;
        DisposeEntries();
    }

    private void DisposeEntries() {
        foreach (var group in Groups) {
            group.Preset?.Dispose();
            foreach (var entry in group.Children) {
                entry.Dispose();
            }
        }
    }

    private enum DialogAction { None, SaveAs, Rename, Delete, Close }
}
