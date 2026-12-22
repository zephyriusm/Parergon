using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Configuration;
using Parergon.App.Models.Exporting;
using Parergon.App.Services;
using Parergon.App.Services.Appearance;
using Parergon.App.Services.Exporting;
using Parergon.Updates;

namespace Parergon.App.Services.Configuration;

/// <summary>Loads defaults and sparse user overrides without writing during startup.</summary>
public sealed class ApplicationConfigurationService
{
    private const           string                   EmbeddedDefaultsResourceName = "config/defaults.json";
    private static readonly JsonSerializerOptions    JsonOptions                  = CreateJsonOptions();
    private readonly        object                   _sync                        = new();
    private readonly        string?                  _settingsPath;
    private readonly        ApplicationConfiguration _defaults;
    private                 JsonObject               _userOverrides;
    private                 bool                     _settingsNeedBackup;

    public ApplicationConfigurationService()
        : this(useEmbeddedDefaults: true, defaultsPath: null, settingsPath: new ApplicationDataPaths().SettingsPath)
    {
    }

    public ApplicationConfigurationService(string? defaultsPath, string? settingsPath)
        : this(useEmbeddedDefaults: false, defaultsPath: defaultsPath, settingsPath: settingsPath)
    {
    }

    /// <summary>创建仅加载内嵌默认配置、不读取也不写入用户 settings.json 的实例（供无头 CLI 命令使用）。</summary>
    public static ApplicationConfigurationService CreateBuiltInDefaultsOnly() =>
        new(useEmbeddedDefaults: true, defaultsPath: null, settingsPath: null);

    internal static ApplicationConfigurationService CreateWithEmbeddedDefaults(string? settingsPath) =>
        new(useEmbeddedDefaults: true, defaultsPath: null, settingsPath: settingsPath);

    private ApplicationConfigurationService(bool useEmbeddedDefaults, string? defaultsPath, string? settingsPath)
    {
        _settingsPath = settingsPath is null ? null : Path.GetFullPath(settingsPath);
        var warnings = new List<string>();
        var builtIn  = new ApplicationConfiguration();
        var (_, defaults) = useEmbeddedDefaults
            ? ReadEmbeddedDefaults(builtIn, warnings)
            : ReadOverrides(defaultsPath, builtIn, warnings, out _);
        _defaults                       = defaults;
        (_userOverrides, Configuration) = ReadOverrides(_settingsPath, _defaults, warnings, out _settingsNeedBackup);
        Warnings                        = warnings.AsReadOnly();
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
    public void SetCameraModelSymbols(bool enabled) =>
        UpdateGlobal(current => current with { CameraModelSymbols = enabled });

    /// <summary>原子更新 Studio 画布尺寸标注繁杂度偏好至 settings.json global 节点。</summary>
    public void SetAnnotationDensity(AnnotationDensityLevel density)
    {
        if (!Enum.IsDefined(density))
        {
            throw new ArgumentOutOfRangeException(nameof(density));
        }

        UpdateGlobal(current => current with { AnnotationDensity = density });
    }

    /// <summary>原子更新隐蔽开发者模式偏好至 settings.json global 节点（false 时自动稀疏移除）。</summary>
    public void SetDeveloperMode(bool enabled) =>
        UpdateGlobal(current => current with { DeveloperMode = enabled });

    private void UpdateGlobal(Func<GlobalConfiguration, GlobalConfiguration> transform) =>
        UpdateSection(
            "global",
            static config => config.Global,
            transform,
            EqualityComparer<GlobalConfiguration>.Default.Equals,
            BuildGlobalOverrides,
            static (config, next) => config with { Global = next });

    private static JsonObject BuildGlobalOverrides(GlobalConfiguration next, GlobalConfiguration defaults)
    {
        var global = new JsonObject();
        if (next.CameraModelSymbols != defaults.CameraModelSymbols)
        {
            global["cameraModelSymbols"] = next.CameraModelSymbols;
        }

        if (next.AnnotationDensity != defaults.AnnotationDensity)
        {
            global["annotationDensity"] = JsonSerializer.SerializeToNode(next.AnnotationDensity, JsonOptions);
        }

        if (next.DeveloperMode != defaults.DeveloperMode)
        {
            global["developerMode"] = next.DeveloperMode;
        }

        return global;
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

    /// <summary>原子更新外观明暗模式至 settings.json appearance 节点。</summary>
    public void SetAppearanceMode(ApplicationTheme mode)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        UpdateAppearance(current => current with { Mode = mode });
    }

    /// <summary>原子更新当前激活的主题 ID 至 settings.json appearance 节点。</summary>
    public void SetActiveThemeId(string themeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(themeId);
        var normalizedId = themeId.Trim();
        UpdateAppearance(current => current with { ActiveThemeId = normalizedId });
    }

    /// <summary>在校验通过后原子写入或更新自定义三色主题至 settings.json。</summary>
    public void UpsertCustomTheme(ThemeDefinition theme, bool activate)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var validation = ThemeSerializer.Validate(theme, allowBuiltInPrefix: false);
        if (!validation.IsValid)
        {
            throw new InvalidOperationException(string.Join(" ", validation.Errors));
        }

        var stored = StoredCustomTheme.FromDefinition(ThemeSerializer.Normalize(theme));
        UpdateAppearance(current =>
        {
            var list  = current.CustomThemes.ToList();
            var index = list.FindIndex(item => string.Equals(item.Id, stored.Id, StringComparison.Ordinal));
            if (index >= 0)
            {
                list[index] = stored;
            }
            else
            {
                if (list.Count >= AppearanceConfiguration.MaxCustomThemes)
                {
                    throw new InvalidOperationException(
                        $"Cannot store more than {AppearanceConfiguration.MaxCustomThemes} custom themes.");
                }

                list.Add(stored);
            }

            return current with
            {
                CustomThemes = list.AsReadOnly(), ActiveThemeId = activate ? stored.Id : current.ActiveThemeId,
            };
        });
    }

    /// <summary>从 settings.json 删除指定自定义主题，必要时回退当前激活主题。</summary>
    public bool RemoveCustomTheme(string themeId, string fallbackThemeId)
    {
        if (string.IsNullOrWhiteSpace(themeId))
        {
            return false;
        }

        var normalizedId = themeId.Trim();
        var removed      = false;
        UpdateAppearance(current =>
        {
            var list  = current.CustomThemes.ToList();
            var index = list.FindIndex(item => string.Equals(item.Id, normalizedId, StringComparison.Ordinal));
            if (index < 0)
            {
                return current;
            }

            removed = true;
            list.RemoveAt(index);
            var nextActive = string.Equals(current.ActiveThemeId, normalizedId, StringComparison.Ordinal)
                ? fallbackThemeId
                : current.ActiveThemeId;
            return current with { CustomThemes = list.AsReadOnly(), ActiveThemeId = nextActive, };
        });
        return removed;
    }

    /// <summary>将外观模式与激活主题恢复为默认值（保留用户已导入主题）。</summary>
    public void ResetAppearance()
    {
        UpdateAppearance(current => current with
        {
            Mode = _defaults.Appearance.Mode, ActiveThemeId = _defaults.Appearance.ActiveThemeId,
        });
    }

    /// <summary>原子更新启动时是否自动静默检查更新（默认为 false，关闭时稀疏移除）。</summary>
    public void SetUpdateAutoCheck(bool enabled) =>
        UpdateUpdateConfiguration(current => current with { AutoCheck = enabled });

    /// <summary>原子更新下载镜像前缀至 settings.json update 节点，空字符串视为恢复直连 GitHub。</summary>
    public void SetUpdateMirrorPrefix(string? mirrorPrefix)
    {
        var normalized = string.IsNullOrWhiteSpace(mirrorPrefix) ? null : mirrorPrefix.Trim();
        if (normalized is not null)
        {
            GitHubReleaseClient.ApplyMirrorPrefix(
                "https://github.com/zephyriusm/Parergon/releases/download/v1.0.0/asset",
                normalized);
        }

        UpdateUpdateConfiguration(current => current with { MirrorPrefix = normalized });
    }

    /// <summary>原子更新用户跳过的更新版本号（规范化为三段语义版本或 null）。</summary>
    public void SetSkippedUpdateVersion(string? version)
    {
        string? normalized = null;
        if (!string.IsNullOrWhiteSpace(version))
        {
            if (!AppVersion.TryParse(version, out var parsed))
            {
                throw new ArgumentException("Skipped version must be a valid MAJOR.MINOR.PATCH version.",
                    nameof(version));
            }

            normalized = parsed.ToString();
        }

        UpdateUpdateConfiguration(current => current with { SkippedVersion = normalized });
    }

    private void UpdateUpdateConfiguration(Func<UpdateConfiguration, UpdateConfiguration> transform) =>
        UpdateSection(
            "update",
            static config => config.Update,
            transform,
            EqualityComparer<UpdateConfiguration>.Default.Equals,
            BuildUpdateOverrides,
            static (config, next) => config with { Update = next });

    private static JsonObject BuildUpdateOverrides(UpdateConfiguration next, UpdateConfiguration defaults)
    {
        var update = new JsonObject();
        if (next.AutoCheck != defaults.AutoCheck)
        {
            update["autoCheck"] = next.AutoCheck;
        }

        if (!string.Equals(next.SkippedVersion, defaults.SkippedVersion, StringComparison.Ordinal))
        {
            update["skippedVersion"] = next.SkippedVersion;
        }

        if (!string.Equals(next.MirrorPrefix, defaults.MirrorPrefix, StringComparison.Ordinal))
        {
            update["mirrorPrefix"] = next.MirrorPrefix;
        }

        return update;
    }

    private void UpdateAppearance(Func<AppearanceConfiguration, AppearanceConfiguration> transform) =>
        UpdateSection(
            "appearance",
            static config => config.Appearance,
            transform,
            AppearanceEquals,
            BuildAppearanceOverrides,
            static (config, next) => config with { Appearance = next });

    private static bool AppearanceEquals(AppearanceConfiguration left, AppearanceConfiguration right) =>
        left.Mode == right.Mode &&
        string.Equals(left.ActiveThemeId, right.ActiveThemeId, StringComparison.Ordinal) &&
        left.CustomThemes.SequenceEqual(right.CustomThemes);

    private static JsonObject BuildAppearanceOverrides(AppearanceConfiguration next, AppearanceConfiguration defaults)
    {
        var appearance = new JsonObject();
        if (next.Mode != defaults.Mode)
        {
            appearance["mode"] = JsonSerializer.SerializeToNode(next.Mode, JsonOptions);
        }

        if (!string.Equals(next.ActiveThemeId, defaults.ActiveThemeId, StringComparison.Ordinal))
        {
            appearance["activeThemeId"] = next.ActiveThemeId;
        }

        if (!next.CustomThemes.SequenceEqual(defaults.CustomThemes))
        {
            var array = new JsonArray();
            foreach (var theme in next.CustomThemes)
            {
                var node = new JsonObject { ["id"] = theme.Id, ["name"] = theme.Name, };
                if (!string.IsNullOrWhiteSpace(theme.Author))
                {
                    node["author"] = theme.Author;
                }

                if (!string.IsNullOrWhiteSpace(theme.Description))
                {
                    node["description"] = theme.Description;
                }

                node["light"] = new JsonObject
                {
                    ["accent"]     = theme.Light.Accent,
                    ["background"] = theme.Light.Background,
                    ["foreground"] = theme.Light.Foreground,
                };
                node["dark"] = new JsonObject
                {
                    ["accent"]     = theme.Dark.Accent,
                    ["background"] = theme.Dark.Background,
                    ["foreground"] = theme.Dark.Foreground,
                };
                array.Add(node);
            }

            appearance["customThemes"] = array;
        }

        return appearance;
    }

    private void UpdateExport(Func<ExportConfiguration, ExportConfiguration> transform) =>
        UpdateSection(
            "export",
            static config => config.Export,
            transform,
            EqualityComparer<ExportConfiguration>.Default.Equals,
            BuildExportOverrides,
            static (config, next) => config with { Export = next });

    private void UpdateSection<TSection>(
        string sectionKey,
        Func<ApplicationConfiguration, TSection> getSection,
        Func<TSection, TSection> transform,
        Func<TSection, TSection, bool> equals,
        Func<TSection, TSection, JsonObject> buildOverrides,
        Func<ApplicationConfiguration, TSection, ApplicationConfiguration> withSection)
    {
        lock (_sync)
        {
            var current = getSection(Configuration);
            var next    = transform(current);
            if (equals(current, next))
            {
                return;
            }

            var nextOverrides = (JsonObject)_userOverrides.DeepClone();
            var sectionNode   = buildOverrides(next, getSection(_defaults));
            if (sectionNode.Count == 0)
            {
                nextOverrides.Remove(sectionKey);
            }
            else
            {
                nextOverrides[sectionKey] = sectionNode;
            }

            nextOverrides["schemaVersion"] = 1;
            Save(nextOverrides);
            _userOverrides = nextOverrides;
            Configuration  = withSection(Configuration, next);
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

        AtomicFileWriter.WriteText(
            _settingsPath,
            overrides.ToJsonString(JsonOptions),
            new AtomicFileWriteOptions
            {
                ConflictMode          = AtomicWriteConflictMode.Overwrite,
                CommitMode            = AtomicWriteCommitMode.Move,
                EnsureParentDirectory = true,
                FlushToDisk           = true,
                RetryOnTransientLock  = true,
                TempFilePrefix        = ".settings-",
                BeforeCommit          = _settingsNeedBackup ? () => BackupInvalidSettings(_settingsPath) : null,
            });
        _settingsNeedBackup = false;
    }

    private static void BackupInvalidSettings(string settingsPath)
    {
        var directory  = Path.GetDirectoryName(settingsPath)!;
        var backupPath = Path.Combine(directory, $"{Path.GetFileName(settingsPath)}.invalid-{Guid.NewGuid():N}.bak");
        try
        {
            File.Copy(settingsPath, backupPath, overwrite: false);
        }
        catch (FileNotFoundException)
        {
            // A removed invalid settings file no longer needs preservation.
        }
    }

    /// <summary>Atomically replaces the settings file, retrying briefly while it is transiently locked.</summary>
    internal static void ReplaceWithRetry(string sourcePath, string destinationPath) =>
        AtomicFileWriter.MoveWithRetry(sourcePath, destinationPath, overwrite: true);

    private const string RetiredTemplateDefaults = "templateDefaults";

    private static (JsonObject Overrides, ApplicationConfiguration Applied) ReadEmbeddedDefaults(
        ApplicationConfiguration baseline,
        ICollection<string> warnings)
    {
        using var stream = typeof(ApplicationConfigurationService).Assembly
            .GetManifestResourceStream(EmbeddedDefaultsResourceName);
        if (stream is null)
        {
            return (new JsonObject(), baseline);
        }

        using var reader = new StreamReader(stream);
        return ReadOverridesFromText(reader.ReadToEnd(), $"embedded:{EmbeddedDefaultsResourceName}", baseline, warnings,
            out _);
    }

    private static (JsonObject Overrides, ApplicationConfiguration Applied) ReadOverrides(
        string? path,
        ApplicationConfiguration baseline,
        ICollection<string> warnings,
        out bool needsBackup)
    {
        needsBackup = false;
        if (path is null)
        {
            return (new JsonObject(), baseline);
        }

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return (new JsonObject(), baseline);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            needsBackup = true;
            var warning = $"Could not load configuration '{path}': {exception.Message}";
            warnings.Add(warning);
            System.Diagnostics.Trace.TraceWarning(warning);
            return (new JsonObject(), baseline);
        }

        return ReadOverridesFromText(text, path, baseline, warnings, out needsBackup);
    }

    private static (JsonObject Overrides, ApplicationConfiguration Applied) ReadOverridesFromText(
        string text,
        string sourceLabel,
        ApplicationConfiguration baseline,
        ICollection<string> warnings,
        out bool needsBackup)
    {
        needsBackup = false;
        try
        {
            var node = JsonNode.Parse(text,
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

            var applied = Apply(baseline, overrides);
            Validate(applied);
            return (overrides, applied);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or JsonException or ArgumentException or InvalidOperationException)
        {
            needsBackup = true;
            var warning = $"Could not load configuration '{sourceLabel}': {exception.Message}";
            warnings.Add(warning);
            System.Diagnostics.Trace.TraceWarning(warning);
            return (new JsonObject(), baseline);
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

        if (!Enum.IsDefined(configuration.Global.AnnotationDensity))
        {
            throw new JsonException("Configuration global.annotationDensity is invalid.");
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

        ValidateAppearance(configuration.Appearance);
        ValidateUpdate(configuration.Update);
    }

    private static void ValidateUpdate(UpdateConfiguration update)
    {
        if (!string.IsNullOrWhiteSpace(update.MirrorPrefix))
        {
            try
            {
                GitHubReleaseClient.ApplyMirrorPrefix("https://example.invalid/asset", update.MirrorPrefix);
            }
            catch (ArgumentException exception)
            {
                throw new JsonException($"Configuration update.mirrorPrefix is invalid: {exception.Message}");
            }
        }

        if (!string.IsNullOrWhiteSpace(update.SkippedVersion) && !AppVersion.TryParse(update.SkippedVersion, out _))
        {
            throw new JsonException("Configuration update.skippedVersion is invalid.");
        }
    }

    private static void ValidateAppearance(AppearanceConfiguration appearance)
    {
        if (!Enum.IsDefined(appearance.Mode))
        {
            throw new JsonException("Configuration appearance.mode is invalid.");
        }

        if (string.IsNullOrWhiteSpace(appearance.ActiveThemeId))
        {
            throw new JsonException("Configuration appearance.activeThemeId must not be empty.");
        }

        if (appearance.CustomThemes.Count > AppearanceConfiguration.MaxCustomThemes)
        {
            throw new JsonException(
                $"Configuration appearance.customThemes exceeds limit of {AppearanceConfiguration.MaxCustomThemes}.");
        }

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var theme in appearance.CustomThemes)
        {
            if (theme is null || theme.Light is null || theme.Dark is null)
            {
                throw new JsonException("Configuration appearance.customThemes contains an incomplete theme.");
            }

            var validation = ThemeSerializer.Validate(theme.ToDefinition(), allowBuiltInPrefix: false);
            if (!validation.IsValid)
            {
                throw new JsonException(
                    "Configuration appearance.customThemes contains an invalid theme: " +
                    string.Join(" ", validation.Errors));
            }

            if (!seenIds.Add(theme.Id.Trim()))
            {
                throw new JsonException($"Configuration appearance.customThemes contains duplicate id '{theme.Id}'.");
            }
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
