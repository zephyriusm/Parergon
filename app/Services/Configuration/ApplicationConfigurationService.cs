using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Parergon.App.Models.Configuration;
using Parergon.App.Models.Exporting;
using Parergon.App.Services.Exporting;

namespace Parergon.App.Services.Configuration;

/// <summary>Loads defaults and sparse user overrides without writing during startup.</summary>
public sealed class ApplicationConfigurationService
{
    private static readonly JsonSerializerOptions    JsonOptions = CreateJsonOptions();
    private readonly        object                   _sync       = new();
    private readonly        string?                  _settingsPath;
    private readonly        ApplicationConfiguration _defaults;
    private                 JsonObject               _userOverrides;
    private                 bool                     _settingsNeedBackup;

    public ApplicationConfigurationService()
        : this(Path.Combine(AppContext.BaseDirectory, "config", "defaults.json"),
            new ApplicationDataPaths().SettingsPath)
    {
    }

    public ApplicationConfigurationService(string? defaultsPath, string? settingsPath)
    {
        _settingsPath = settingsPath is null ? null : Path.GetFullPath(settingsPath);
        var warnings         = new List<string>();
        var builtIn          = new ApplicationConfiguration();
        var defaultOverrides = ReadOverrides(defaultsPath, builtIn, warnings, out _);
        _defaults      = Apply(builtIn, defaultOverrides);
        _userOverrides = ReadOverrides(_settingsPath, _defaults, warnings, out _settingsNeedBackup);
        Configuration  = Apply(_defaults, _userOverrides);
        Warnings       = warnings.AsReadOnly();
    }

    public ApplicationConfiguration Configuration
    {
        get;
        private set;
    }

    public IReadOnlyList<string> Warnings
    {
        get;
    }

    public event EventHandler? Changed;

    /// <summary>Commits a sparse user preference before publishing the new state.</summary>
    public void SetCameraModelSymbols(bool enabled)
    {
        lock (_sync)
        {
            if (Configuration.Global.CameraModelSymbols == enabled)
            {
                return;
            }

            var nextOverrides = (JsonObject)_userOverrides.DeepClone();
            var global        = nextOverrides["global"] as JsonObject ?? new JsonObject();
            if (enabled == _defaults.Global.CameraModelSymbols)
            {
                global.Remove("cameraModelSymbols");
            }
            else
            {
                global["cameraModelSymbols"] = enabled;
            }

            if (global.Count == 0)
            {
                nextOverrides.Remove("global");
            }
            else
            {
                nextOverrides["global"] = global;
            }

            nextOverrides["schemaVersion"] = 1;
            Save(nextOverrides);
            _userOverrides = nextOverrides;
            Configuration = Configuration with { Global = Configuration.Global with { CameraModelSymbols = enabled }, };
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Commits default export parameters as sparse user overrides.</summary>
    public void SetExportDefaults(
        string? defaultOutputFolder,
        OutputFormatMode defaultFormatMode,
        int defaultJpegQuality,
        bool appendSuffix,
        string? outputSuffix)
    {
        if (!Enum.IsDefined(defaultFormatMode))
        {
            throw new ArgumentOutOfRangeException(nameof(defaultFormatMode));
        }

        var normalizedQuality = Math.Clamp(defaultJpegQuality, 0, 100);
        var normalizedSuffix  = outputSuffix ?? string.Empty;
        if (!OutputPathPlanner.IsValidFileNameSuffix(normalizedSuffix))
        {
            throw new ArgumentException("The output file name suffix is invalid.", nameof(outputSuffix));
        }

        var normalizedFolder = string.IsNullOrWhiteSpace(defaultOutputFolder)
            ? null
            : Path.GetFullPath(defaultOutputFolder.Trim());
        if (normalizedFolder is not null && _defaults.Export.DefaultOutputFolder is null)
        {
            var systemDefault = DefaultOutputFolderProvider.GetDefaultFolder();
            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (!string.IsNullOrEmpty(systemDefault) && string.Equals(normalizedFolder, systemDefault, comparison))
            {
                normalizedFolder = null;
            }
        }

        UpdateExport(current => current with
        {
            DefaultOutputFolder = normalizedFolder,
            DefaultFormatMode = defaultFormatMode,
            DefaultJpegQuality = normalizedQuality,
            AppendSuffix = appendSuffix,
            OutputSuffix = normalizedSuffix,
        });
    }

    /// <summary>Commits whether export clicks skip the confirmation modal.</summary>
    public void SetSkipExportDialog(bool skip)
    {
        UpdateExport(current => current with { SkipExportDialog = skip });
    }

    private void UpdateExport(Func<ExportConfiguration, ExportConfiguration> transform)
    {
        lock (_sync)
        {
            var nextExport = transform(Configuration.Export);
            if (nextExport == Configuration.Export)
            {
                return;
            }

            var nextOverrides = (JsonObject)_userOverrides.DeepClone();
            var export        = BuildExportOverrides(nextExport, _defaults.Export);
            if (export.Count == 0)
            {
                nextOverrides.Remove("export");
            }
            else
            {
                nextOverrides["export"] = export;
            }

            nextOverrides["schemaVersion"] = 1;
            Save(nextOverrides);
            _userOverrides = nextOverrides;
            Configuration  = Configuration with { Export = nextExport };
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static JsonObject BuildExportOverrides(ExportConfiguration next, ExportConfiguration defaults)
    {
        var export = new JsonObject();
        var folderComparison =
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(next.DefaultOutputFolder, defaults.DefaultOutputFolder, folderComparison))
        {
            export["defaultOutputFolder"] = next.DefaultOutputFolder;
        }

        if (next.DefaultFormatMode != defaults.DefaultFormatMode)
        {
            export["defaultFormatMode"] = JsonSerializer.SerializeToNode(next.DefaultFormatMode, JsonOptions);
        }

        if (next.DefaultJpegQuality != defaults.DefaultJpegQuality)
        {
            export["defaultJpegQuality"] = next.DefaultJpegQuality;
        }

        if (next.AppendSuffix != defaults.AppendSuffix)
        {
            export["appendSuffix"] = next.AppendSuffix;
        }

        if (!string.Equals(next.OutputSuffix, defaults.OutputSuffix, StringComparison.Ordinal))
        {
            export["outputSuffix"] = next.OutputSuffix;
        }

        if (next.SkipExportDialog != defaults.SkipExportDialog)
        {
            export["skipExportDialog"] = next.SkipExportDialog;
        }

        return export;
    }

    private void Save(JsonObject overrides)
    {
        if (_settingsPath is null)
        {
            return;
        }

        var directory = Path.GetDirectoryName(_settingsPath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".settings-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporaryPath, overrides.ToJsonString(JsonOptions));
            if (_settingsNeedBackup)
            {
                var backupPath = Path.Combine(directory,
                    $"{Path.GetFileName(_settingsPath)}.invalid-{Guid.NewGuid():N}.bak");
                try
                {
                    File.Copy(_settingsPath, backupPath, overwrite: false);
                }
                catch (FileNotFoundException)
                {
                    // A removed invalid settings file no longer needs preservation.
                }
            }

            ReplaceWithRetry(temporaryPath, _settingsPath);
            _settingsNeedBackup = false;
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    // Windows refuses to replace a file while another process (antivirus or search
    // indexing, typically right after the backup copy reads it) briefly holds it open.
    private static readonly TimeSpan[] ReplaceRetryDelays =
    [
        TimeSpan.FromMilliseconds(20), TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(200)
    ];

    /// <summary>Atomically replaces the settings file, retrying briefly while it is transiently locked.</summary>
    internal static void ReplaceWithRetry(string sourcePath, string destinationPath)
    {
        for (var attempt = 0;; attempt++)
        {
            try
            {
                File.Move(sourcePath, destinationPath, overwrite: true);
                return;
            }
            catch (Exception exception) when (attempt < ReplaceRetryDelays.Length
                                              && exception is UnauthorizedAccessException or IOException
                                              && exception is not (FileNotFoundException or DirectoryNotFoundException
                                                  or PathTooLongException))
            {
                Thread.Sleep(ReplaceRetryDelays[attempt]);
            }
        }
    }

    private const string RetiredTemplateDefaults = "templateDefaults";

    private static JsonObject ReadOverrides(
        string? path,
        ApplicationConfiguration baseline,
        ICollection<string> warnings,
        out bool needsBackup)
    {
        needsBackup = false;
        if (path is null)
        {
            return new JsonObject();
        }

        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path),
                documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false, });
            if (node is not JsonObject overrides)
            {
                throw new JsonException("Configuration must be a JSON object.");
            }

            if (overrides["schemaVersion"] is not JsonValue version
                || !version.TryGetValue<int>(out var schemaVersion) || schemaVersion != 1)
            {
                throw new JsonException("Configuration schemaVersion must be 1.");
            }

            // Template defaults were retired: new templates start from a layout. An older settings file
            // keeps working; the section is dropped the next time settings are saved.
            overrides.Remove(RetiredTemplateDefaults);

            Validate(Apply(baseline, overrides));
            return overrides;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new JsonObject();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or JsonException or ArgumentException or InvalidOperationException)
        {
            needsBackup = true;
            var warning = $"Could not load configuration '{path}': {exception.Message}";
            warnings.Add(warning);
            System.Diagnostics.Trace.TraceWarning(warning);
            return new JsonObject();
        }
    }

    private static ApplicationConfiguration Apply(ApplicationConfiguration baseline, JsonObject overrides)
    {
        var merged = JsonSerializer.SerializeToNode(baseline, JsonOptions)!.AsObject();
        Merge(merged, overrides);
        return merged.Deserialize<ApplicationConfiguration>(JsonOptions)
               ?? throw new JsonException("Configuration cannot be null.");
    }

    private static void Merge(JsonObject target, JsonObject overrides)
    {
        foreach (var property in overrides)
        {
            if (property.Value is JsonObject patch && target[property.Key] is JsonObject current)
            {
                Merge(current, patch);
            }
            else
            {
                target[property.Key] = property.Value?.DeepClone();
            }
        }
    }

    private static void Validate(ApplicationConfiguration configuration)
    {
        if (configuration.SchemaVersion != 1)
        {
            throw new JsonException("Configuration schemaVersion must be 1.");
        }

        if (configuration.Export.DefaultJpegQuality is < 0 or > 100)
        {
            throw new JsonException("Configuration export.defaultJpegQuality must be between 0 and 100.");
        }

        if (configuration.Export.OutputSuffix is null
            || !OutputPathPlanner.IsValidFileNameSuffix(configuration.Export.OutputSuffix))
        {
            throw new JsonException("Configuration export.outputSuffix is invalid.");
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = false,
            NumberHandling              = JsonNumberHandling.Strict,
            RespectNullableAnnotations  = true,
            UnmappedMemberHandling      = JsonUnmappedMemberHandling.Disallow,
            WriteIndented               = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }
}
