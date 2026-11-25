using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Appearance;

/// <summary>主题 JSON 严格序列化、白名单校验与导出规范化工具。</summary>
public static partial class ThemeSerializer
{
    public const int CurrentFormatVersion = 1;
    public const int MaxFileSizeBytes     = 128 * 1024;

    private static readonly HashSet<string> AllowedTopLevelKeys = new(StringComparer.Ordinal)
    {
        "formatVersion", "id", "name", "author", "description", "accent", "surfaces", "tokens", "metrics"
    };

    private static readonly HashSet<string> AllowedVariantKeys = new(StringComparer.Ordinal)
    {
        "light", "dark"
    };

    private static readonly HashSet<string> AllowedSurfaceKeys = new(StringComparer.Ordinal)
    {
        "window", "panel", "surface", "workspace", "workspaceStage", "chrome", "tabBar"
    };

    private static readonly HashSet<string> AllowedMetricKeys = new(StringComparer.Ordinal)
    {
        "radiusControl", "radiusLarge", "controlHeight"
    };

    public static readonly IReadOnlySet<string> AllowedTokenKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        "Brush.Text.Primary",
        "Brush.Text.Secondary",
        "Brush.Text.Tertiary",
        "Brush.Border.Default",
        "Brush.Border.Strong",
        "Brush.Divider",
        "Brush.Background.Muted",
        "Brush.Status.Success",
        "Brush.Status.Warning",
        "Brush.Status.Error",
        "Brush.Accent.Default",
        "Brush.Accent.Hover",
        "Brush.Accent.Pressed",
        "Brush.Accent.Soft",
        "Brush.Accent.SoftHover",
        "Brush.Accent.Foreground",
    };

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{2,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidIdRegex();

    public static ThemeImportResult ParseAndValidate(string jsonText, bool allowBuiltInPrefix = false)
    {
        if (string.IsNullOrWhiteSpace(jsonText))
        {
            return new ThemeImportResult(false, null, "Theme file is empty.");
        }

        var byteCount = Encoding.UTF8.GetByteCount(jsonText);
        if (byteCount > MaxFileSizeBytes)
        {
            return new ThemeImportResult(false, null, $"Theme file exceeds maximum size of {MaxFileSizeBytes / 1024} KB.");
        }

        if (HasDuplicatePropertyKeys(jsonText, out var duplicateError))
        {
            return new ThemeImportResult(false, null, duplicateError);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(jsonText, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling     = JsonCommentHandling.Disallow,
            });
        }
        catch (JsonException exception)
        {
            return new ThemeImportResult(false, null, $"Invalid JSON syntax: {exception.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new ThemeImportResult(false, null, "Theme root must be a JSON object.");
            }

            var errors = new List<string>();
            foreach (var prop in root.EnumerateObject())
            {
                if (!AllowedTopLevelKeys.Contains(prop.Name))
                {
                    errors.Add($"Unsupported property '{prop.Name}'.");
                }
            }

            if (!root.TryGetProperty("formatVersion", out var versionEl) ||
                versionEl.ValueKind != JsonValueKind.Number ||
                !versionEl.TryGetInt32(out var version) ||
                version != CurrentFormatVersion)
            {
                errors.Add($"formatVersion must be {CurrentFormatVersion}.");
            }

            var id          = ReadOptionalString(root, "id", errors) ?? "";
            var name        = ReadOptionalString(root, "name", errors) ?? "";
            var author      = ReadOptionalString(root, "author", errors);
            var description = ReadOptionalString(root, "description", errors);

            ThemeAccentPair? accent = null;
            if (!root.TryGetProperty("accent", out var accentEl) || accentEl.ValueKind != JsonValueKind.Object)
            {
                errors.Add("Missing required 'accent' object.");
            }
            else
            {
                foreach (var prop in accentEl.EnumerateObject())
                {
                    if (!AllowedVariantKeys.Contains(prop.Name))
                    {
                        errors.Add($"Unsupported accent variant '{prop.Name}'.");
                    }
                }

                var lightAccent = ReadOptionalString(accentEl, "light", errors) ?? "";
                var darkAccent  = ReadOptionalString(accentEl, "dark", errors) ?? "";
                accent = new ThemeAccentPair(lightAccent, darkAccent);
            }

            var surfaces = ParseSurfaces(root, errors);
            var tokens   = ParseTokens(root, errors);
            var metrics  = ParseMetrics(root, errors);

            if (errors.Count > 0 || accent is null)
            {
                return new ThemeImportResult(false, null, string.Join(" ", errors));
            }

            var candidate = new ThemeDefinition
            {
                FormatVersion = CurrentFormatVersion,
                Id            = id,
                Name          = name.Trim(),
                Author        = author?.Trim(),
                Description   = description?.Trim(),
                Source        = id.StartsWith("builtin.", StringComparison.OrdinalIgnoreCase)
                    ? ThemeSourceKind.BuiltIn
                    : ThemeSourceKind.User,
                Accent   = accent,
                Surfaces = surfaces,
                Tokens   = tokens,
                Metrics  = metrics,
            };

            var validation = Validate(candidate, allowBuiltInPrefix);
            if (!validation.IsValid)
            {
                return new ThemeImportResult(false, null, string.Join(" ", validation.Errors));
            }

            return new ThemeImportResult(true, Normalize(candidate), null);
        }
    }

    public static ThemeValidationResult Validate(ThemeDefinition theme, bool allowBuiltInPrefix = true)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var errors = new List<string>();

        if (theme.FormatVersion != CurrentFormatVersion)
        {
            errors.Add($"formatVersion must be {CurrentFormatVersion}.");
        }

        if (string.IsNullOrWhiteSpace(theme.Id) || !ValidIdRegex().IsMatch(theme.Id))
        {
            errors.Add("Theme id must match ^[a-z0-9][a-z0-9._-]{2,63}$.");
        }
        else
        {
            var baseName = theme.Id.Split('.')[0];
            if (ReservedDeviceNames.Contains(theme.Id) || ReservedDeviceNames.Contains(baseName))
            {
                errors.Add($"Theme id '{theme.Id}' uses a reserved system name.");
            }

            if (!allowBuiltInPrefix && theme.Id.StartsWith("builtin.", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("User themes cannot use the 'builtin.' id prefix.");
            }
        }

        ValidateTextField("name", theme.Name, required: true, maxLength: 48, errors);
        ValidateTextField("author", theme.Author, required: false, maxLength: 64, errors);
        ValidateTextField("description", theme.Description, required: false, maxLength: 200, errors);

        if (!TryNormalizeHex(theme.Accent.Light, requireOpaque: true, out _))
        {
            errors.Add("accent.light must be an opaque #RRGGBB or #FFRRGGBB hex color.");
        }

        if (!TryNormalizeHex(theme.Accent.Dark, requireOpaque: true, out _))
        {
            errors.Add("accent.dark must be an opaque #RRGGBB or #FFRRGGBB hex color.");
        }

        ValidateSurfacePalette("surfaces.light", theme.Surfaces?.Light, errors);
        ValidateSurfacePalette("surfaces.dark", theme.Surfaces?.Dark, errors);
        ValidateTokenDictionary("tokens.light", theme.Tokens?.Light, errors);
        ValidateTokenDictionary("tokens.dark", theme.Tokens?.Dark, errors);

        if (theme.Metrics is { } metrics)
        {
            ValidateMetric("metrics.radiusControl", metrics.RadiusControl, 0, 16, errors);
            ValidateMetric("metrics.radiusLarge", metrics.RadiusLarge, 0, 20, errors);
            ValidateMetric("metrics.controlHeight", metrics.ControlHeight, 26, 40, errors);
        }

        return errors.Count == 0
            ? ThemeValidationResult.Valid
            : new ThemeValidationResult(false, errors);
    }

    public static ThemeDefinition PrepareForExport(ThemeDefinition theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var validation = Validate(theme, allowBuiltInPrefix: true);
        if (!validation.IsValid)
        {
            throw new InvalidOperationException("Cannot export an invalid theme: " + string.Join(" ", validation.Errors));
        }

        var exportId = theme.Id.StartsWith("builtin.", StringComparison.OrdinalIgnoreCase)
            ? "user." + theme.Id["builtin.".Length..] + "-custom"
            : theme.Id;

        var prepared = Normalize(theme with
        {
            Id     = exportId,
            Source = ThemeSourceKind.User,
        });

        var exportValidation = Validate(prepared, allowBuiltInPrefix: false);
        if (!exportValidation.IsValid)
        {
            throw new InvalidOperationException("Prepared export theme failed validation: " +
                                                string.Join(" ", exportValidation.Errors));
        }

        return prepared;
    }

    public static string Serialize(ThemeDefinition theme)
    {
        var validation = Validate(theme, allowBuiltInPrefix: true);
        if (!validation.IsValid)
        {
            throw new InvalidOperationException("Cannot serialize an invalid theme: " + string.Join(" ", validation.Errors));
        }

        var normalized = Normalize(theme);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("formatVersion", normalized.FormatVersion);
            writer.WriteString("id", normalized.Id);
            writer.WriteString("name", normalized.Name);
            if (!string.IsNullOrEmpty(normalized.Author))
            {
                writer.WriteString("author", normalized.Author);
            }

            if (!string.IsNullOrEmpty(normalized.Description))
            {
                writer.WriteString("description", normalized.Description);
            }

            writer.WriteStartObject("accent");
            writer.WriteString("light", normalized.Accent.Light);
            writer.WriteString("dark", normalized.Accent.Dark);
            writer.WriteEndObject();

            if (normalized.Surfaces is { } surfaces && (HasAnySurface(surfaces.Light) || HasAnySurface(surfaces.Dark)))
            {
                writer.WriteStartObject("surfaces");
                WriteSurfacePalette(writer, "light", surfaces.Light);
                WriteSurfacePalette(writer, "dark", surfaces.Dark);
                writer.WriteEndObject();
            }

            if (normalized.Tokens is { } tokens && (tokens.Light is { Count: > 0 } || tokens.Dark is { Count: > 0 }))
            {
                writer.WriteStartObject("tokens");
                WriteTokenDictionary(writer, "light", tokens.Light);
                WriteTokenDictionary(writer, "dark", tokens.Dark);
                writer.WriteEndObject();
            }

            if (normalized.Metrics is { } metrics &&
                (metrics.RadiusControl.HasValue || metrics.RadiusLarge.HasValue || metrics.ControlHeight.HasValue))
            {
                writer.WriteStartObject("metrics");
                if (metrics.RadiusControl.HasValue)
                {
                    writer.WriteNumber("radiusControl", metrics.RadiusControl.Value);
                }

                if (metrics.RadiusLarge.HasValue)
                {
                    writer.WriteNumber("radiusLarge", metrics.RadiusLarge.Value);
                }

                if (metrics.ControlHeight.HasValue)
                {
                    writer.WriteNumber("controlHeight", metrics.ControlHeight.Value);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static bool TryParseArgb(string? text, out ArgbColor argb)
    {
        argb = default;
        if (!TryNormalizeHex(text, requireOpaque: false, out var normalized))
        {
            return false;
        }

        argb = ArgbColor.Parse(normalized);
        return true;
    }

    public static bool TryNormalizeHex(string? text, bool requireOpaque, out string normalizedArgb)
    {
        normalizedArgb = "";
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var raw = text.Trim();
        if (raw[0] != '#' || raw.Length is not (7 or 9))
        {
            return false;
        }

        if (!uint.TryParse(raw.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        if (raw.Length == 7)
        {
            normalizedArgb = "#FF" + raw[1..].ToUpperInvariant();
            return true;
        }

        var alpha = (byte)(value >> 24);
        if (requireOpaque && alpha != 255)
        {
            return false;
        }

        normalizedArgb = "#" + raw[1..].ToUpperInvariant();
        return true;
    }

    private static ThemeDefinition Normalize(ThemeDefinition theme)
    {
        TryNormalizeHex(theme.Accent.Light, requireOpaque: true, out var lightAccent);
        TryNormalizeHex(theme.Accent.Dark, requireOpaque: true, out var darkAccent);

        return theme with
        {
            FormatVersion = CurrentFormatVersion,
            Id            = theme.Id.Trim(),
            Name          = theme.Name.Trim(),
            Author        = string.IsNullOrWhiteSpace(theme.Author) ? null : theme.Author.Trim(),
            Description   = string.IsNullOrWhiteSpace(theme.Description) ? null : theme.Description.Trim(),
            Accent        = new ThemeAccentPair(FormatOpaque(lightAccent), FormatOpaque(darkAccent)),
            Surfaces      = theme.Surfaces is null
                ? null
                : new ThemeSurfaceOverrides(NormalizeSurface(theme.Surfaces.Light), NormalizeSurface(theme.Surfaces.Dark)),
            Tokens = theme.Tokens is null
                ? null
                : new ThemeTokenOverrides(NormalizeTokens(theme.Tokens.Light), NormalizeTokens(theme.Tokens.Dark)),
        };
    }

    private static string FormatOpaque(string argb) =>
        argb.StartsWith("#FF", StringComparison.Ordinal) ? "#" + argb[3..] : argb;

    private static ThemeSurfacePalette? NormalizeSurface(ThemeSurfacePalette? palette)
    {
        if (palette is null)
        {
            return null;
        }

        string? Norm(string? value) => TryNormalizeHex(value, requireOpaque: true, out var argb) ? FormatOpaque(argb) : value;
        return new ThemeSurfacePalette(
            Norm(palette.Window),
            Norm(palette.Panel),
            Norm(palette.Surface),
            Norm(palette.Workspace),
            Norm(palette.WorkspaceStage),
            Norm(palette.Chrome),
            Norm(palette.TabBar));
    }

    private static IReadOnlyDictionary<string, string>? NormalizeTokens(IReadOnlyDictionary<string, string>? tokens)
    {
        if (tokens is null || tokens.Count == 0)
        {
            return null;
        }

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in tokens.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            result[key] = TryNormalizeHex(value, requireOpaque: false, out var argb) ? argb : value;
        }

        return result;
    }

    private static bool HasDuplicatePropertyKeys(string jsonText, out string error)
    {
        error = "";
        try
        {
            var bytes  = Encoding.UTF8.GetBytes(jsonText);
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
            {
                AllowTrailingCommas = false,
                CommentHandling     = JsonCommentHandling.Disallow,
            });
            var stack = new Stack<HashSet<string>?>();
            while (reader.Read())
            {
                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        stack.Push(new HashSet<string>(StringComparer.Ordinal));
                        break;
                    case JsonTokenType.StartArray:
                        stack.Push(null);
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        if (stack.Count > 0)
                        {
                            stack.Pop();
                        }

                        break;
                    case JsonTokenType.PropertyName:
                        var name = reader.GetString() ?? "";
                        if (stack.Count > 0 && stack.Peek() is { } keys && !keys.Add(name))
                        {
                            error = $"Duplicate JSON property '{name}'.";
                            return true;
                        }

                        break;
                }
            }
        }
        catch (JsonException)
        {
            // 语法错误交给 JsonDocument.Parse 输出明确异常消息。
        }

        return false;
    }

    private static string? ReadOptionalString(JsonElement obj, string key, List<string> errors)
    {
        if (!obj.TryGetProperty(key, out var prop) || prop.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (prop.ValueKind != JsonValueKind.String)
        {
            errors.Add($"Property '{key}' must be a string.");
            return null;
        }

        return prop.GetString();
    }

    private static ThemeSurfaceOverrides? ParseSurfaces(JsonElement root, List<string> errors)
    {
        if (!root.TryGetProperty("surfaces", out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (el.ValueKind != JsonValueKind.Object)
        {
            errors.Add("'surfaces' must be a JSON object.");
            return null;
        }

        foreach (var prop in el.EnumerateObject())
        {
            if (!AllowedVariantKeys.Contains(prop.Name))
            {
                errors.Add($"Unsupported surfaces variant '{prop.Name}'.");
            }
        }

        return new ThemeSurfaceOverrides(
            ParseSurfacePalette(el, "light", errors),
            ParseSurfacePalette(el, "dark", errors));
    }

    private static ThemeSurfacePalette? ParseSurfacePalette(JsonElement parent, string key, List<string> errors)
    {
        if (!parent.TryGetProperty(key, out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (el.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"'surfaces.{key}' must be a JSON object.");
            return null;
        }

        foreach (var prop in el.EnumerateObject())
        {
            if (!AllowedSurfaceKeys.Contains(prop.Name))
            {
                errors.Add($"Unsupported surface key 'surfaces.{key}.{prop.Name}'.");
            }
        }

        return new ThemeSurfacePalette(
            Window: ReadOptionalString(el, "window", errors),
            Panel: ReadOptionalString(el, "panel", errors),
            Surface: ReadOptionalString(el, "surface", errors),
            Workspace: ReadOptionalString(el, "workspace", errors),
            WorkspaceStage: ReadOptionalString(el, "workspaceStage", errors),
            Chrome: ReadOptionalString(el, "chrome", errors),
            TabBar: ReadOptionalString(el, "tabBar", errors));
    }

    private static ThemeTokenOverrides? ParseTokens(JsonElement root, List<string> errors)
    {
        if (!root.TryGetProperty("tokens", out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (el.ValueKind != JsonValueKind.Object)
        {
            errors.Add("'tokens' must be a JSON object.");
            return null;
        }

        foreach (var prop in el.EnumerateObject())
        {
            if (!AllowedVariantKeys.Contains(prop.Name))
            {
                errors.Add($"Unsupported tokens variant '{prop.Name}'.");
            }
        }

        return new ThemeTokenOverrides(
            ParseTokenDictionary(el, "light", errors),
            ParseTokenDictionary(el, "dark", errors));
    }

    private static IReadOnlyDictionary<string, string>? ParseTokenDictionary(JsonElement parent, string key, List<string> errors)
    {
        if (!parent.TryGetProperty(key, out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (el.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"'tokens.{key}' must be a JSON object.");
            return null;
        }

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var prop in el.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.String)
            {
                errors.Add($"Token 'tokens.{key}.{prop.Name}' must be a hex string.");
                continue;
            }

            map[prop.Name] = prop.Value.GetString() ?? "";
        }

        return map;
    }

    private static ThemeMetricOverrides? ParseMetrics(JsonElement root, List<string> errors)
    {
        if (!root.TryGetProperty("metrics", out var el) || el.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (el.ValueKind != JsonValueKind.Object)
        {
            errors.Add("'metrics' must be a JSON object.");
            return null;
        }

        foreach (var prop in el.EnumerateObject())
        {
            if (!AllowedMetricKeys.Contains(prop.Name))
            {
                errors.Add($"Unsupported metric '{prop.Name}'.");
            }
        }

        double? ReadNumber(string key)
        {
            if (!el.TryGetProperty(key, out var prop) || prop.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (prop.ValueKind != JsonValueKind.Number || !prop.TryGetDouble(out var number))
            {
                errors.Add($"'metrics.{key}' must be a finite number.");
                return null;
            }

            return number;
        }

        return new ThemeMetricOverrides(
            ReadNumber("radiusControl"),
            ReadNumber("radiusLarge"),
            ReadNumber("controlHeight"));
    }

    private static void ValidateTextField(string field, string? value, bool required, int maxLength, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                errors.Add($"Property '{field}' is required.");
            }

            return;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            errors.Add($"Property '{field}' exceeds {maxLength} characters.");
        }

        if (trimmed.Any(char.IsControl))
        {
            errors.Add($"Property '{field}' cannot contain control characters.");
        }
    }

    private static void ValidateSurfacePalette(string prefix, ThemeSurfacePalette? palette, List<string> errors)
    {
        if (palette is null)
        {
            return;
        }

        void Check(string name, string? value)
        {
            if (value is not null && !TryNormalizeHex(value, requireOpaque: true, out _))
            {
                errors.Add($"{prefix}.{name} must be an opaque #RRGGBB or #FFRRGGBB hex color.");
            }
        }

        Check("window", palette.Window);
        Check("panel", palette.Panel);
        Check("surface", palette.Surface);
        Check("workspace", palette.Workspace);
        Check("workspaceStage", palette.WorkspaceStage);
        Check("chrome", palette.Chrome);
        Check("tabBar", palette.TabBar);
    }

    private static void ValidateTokenDictionary(string prefix, IReadOnlyDictionary<string, string>? tokens, List<string> errors)
    {
        if (tokens is null)
        {
            return;
        }

        foreach (var (key, value) in tokens)
        {
            if (!AllowedTokenKeys.Contains(key))
            {
                errors.Add($"Token '{prefix}.{key}' is not in the allowed semantic brush whitelist.");
            }
            else if (!TryNormalizeHex(value, requireOpaque: false, out _))
            {
                errors.Add($"Token '{prefix}.{key}' must be a valid #RRGGBB or #AARRGGBB hex color.");
            }
        }
    }

    private static void ValidateMetric(string field, double? value, double min, double max, List<string> errors)
    {
        if (!value.HasValue)
        {
            return;
        }

        if (!double.IsFinite(value.Value) || value.Value < min || value.Value > max)
        {
            errors.Add($"{field} must be between {min} and {max}.");
        }
    }

    private static bool HasAnySurface(ThemeSurfacePalette? palette) =>
        palette is not null && (
            palette.Window is not null || palette.Panel is not null || palette.Surface is not null ||
            palette.Workspace is not null || palette.WorkspaceStage is not null ||
            palette.Chrome is not null || palette.TabBar is not null);

    private static void WriteSurfacePalette(Utf8JsonWriter writer, string key, ThemeSurfacePalette? palette)
    {
        if (!HasAnySurface(palette))
        {
            return;
        }

        writer.WriteStartObject(key);
        void Write(string name, string? value)
        {
            if (value is not null)
            {
                writer.WriteString(name, value);
            }
        }

        Write("window", palette!.Window);
        Write("panel", palette.Panel);
        Write("surface", palette.Surface);
        Write("workspace", palette.Workspace);
        Write("workspaceStage", palette.WorkspaceStage);
        Write("chrome", palette.Chrome);
        Write("tabBar", palette.TabBar);
        writer.WriteEndObject();
    }

    private static void WriteTokenDictionary(Utf8JsonWriter writer, string key, IReadOnlyDictionary<string, string>? tokens)
    {
        if (tokens is null || tokens.Count == 0)
        {
            return;
        }

        writer.WriteStartObject(key);
        foreach (var pair in tokens.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            writer.WriteString(pair.Key, pair.Value);
        }

        writer.WriteEndObject();
    }
}
