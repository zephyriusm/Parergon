using System.Diagnostics;
using System.Text.Json;

namespace Parergon.App.Services.Templates;

/// <summary>Persists the user's choice to skip confirmation when leaving unsaved template edits.</summary>
public sealed class TemplateExitPreferences {
    private static readonly JsonSerializerOptions JsonOptions = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
    private readonly string? _preferencePath;

    public TemplateExitPreferences()
        : this(new ApplicationDataPaths().TemplateExitPreferencePath) {
    }

    public TemplateExitPreferences(string? preferencePath) {
        if (preferencePath is null) {
            return;
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(preferencePath);
        _preferencePath = Path.GetFullPath(preferencePath);
        SuppressUnsavedChangesConfirmation = ReadPreference(_preferencePath);
    }

    public bool SuppressUnsavedChangesConfirmation { get; private set; }

    public void SetSuppressUnsavedChangesConfirmation(bool value) {
        if (_preferencePath is not null) {
            var json = JsonSerializer.Serialize(new PersistedPreference {
                SuppressUnsavedChangesConfirmation = value,
            }, JsonOptions);
            LegacyApplicationDataMigration.WriteAtomic(_preferencePath, json, overwrite: true);
        }
        SuppressUnsavedChangesConfirmation = value;
    }

    private static bool ReadPreference(string path) {
        try {
            var preference = JsonSerializer.Deserialize<PersistedPreference>(File.ReadAllText(path), JsonOptions);
            if (preference?.SuppressUnsavedChangesConfirmation is { } value) {
                return value;
            }
            Trace.WriteLine($"Template exit preference '{path}' does not contain a Boolean suppression preference.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) {
            Trace.WriteLine($"Template exit preference '{path}' could not be loaded: {exception.Message}");
        }
        return false;
    }

    private sealed class PersistedPreference {
        public bool? SuppressUnsavedChangesConfirmation { get; init; }
    }
}
