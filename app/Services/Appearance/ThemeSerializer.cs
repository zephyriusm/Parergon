using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Appearance;

/// <summary>三色主题 JSON 严格序列化、白名单校验与导出规范化工具。</summary>
public static partial class ThemeSerializer
{
    public const int CurrentFormatVersion = 1;
    public const int MaxFileSizeBytes     = 128 * 1024;
    public const double MinimumPairAbsLc  = 45.0;

    private static readonly HashSet<string> AllowedTopLevelKeys = new(StringComparer.Ordinal)
    {
        "formatVersion", "id", "name", "author", "description", "light", "dark"
    };

    private static readonly HashSet<string> AllowedColorKeys = new(StringComparer.Ordinal)
    {
        "accent", "background", "foreground"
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
            var light       = ParseColorSet(root, "light", errors);
            var dark        = ParseColorSet(root, "dark", errors);

            if (errors.Count > 0 || light is null || dark is null)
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
                Light = light,
                Dark  = dark,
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

        ValidateColorSet("light", theme.Light, errors);
        ValidateColorSet("dark", theme.Dark, errors);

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

            WriteColorSet(writer, "light", normalized.Light);
            WriteColorSet(writer, "dark", normalized.Dark);
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public static ThemeDefinition Normalize(ThemeDefinition theme) =>
        theme with
        {
            FormatVersion = CurrentFormatVersion,
            Id            = theme.Id.Trim(),
            Name          = theme.Name.Trim(),
            Author        = string.IsNullOrWhiteSpace(theme.Author) ? null : theme.Author.Trim(),
            Description   = string.IsNullOrWhiteSpace(theme.Description) ? null : theme.Description.Trim(),
            Light         = NormalizeColorSet(theme.Light),
            Dark          = NormalizeColorSet(theme.Dark),
        };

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

    public static string FormatOpaque(string hex) =>
        TryNormalizeHex(hex, requireOpaque: true, out var argb)
            ? "#" + argb[3..]
            : hex;

    private static ThemeColorSet NormalizeColorSet(ThemeColorSet set) =>
        new(
            Accent: FormatOpaque(set.Accent),
            Background: FormatOpaque(set.Background),
            Foreground: FormatOpaque(set.Foreground));

    private static void WriteColorSet(Utf8JsonWriter writer, string propertyName, ThemeColorSet set)
    {
        writer.WriteStartObject(propertyName);
        writer.WriteString("accent", set.Accent);
        writer.WriteString("background", set.Background);
        writer.WriteString("foreground", set.Foreground);
        writer.WriteEndObject();
    }

    private static ThemeColorSet? ParseColorSet(JsonElement root, string variant, List<string> errors)
    {
        if (!root.TryGetProperty(variant, out var el) || el.ValueKind != JsonValueKind.Object)
        {
            errors.Add($"Missing required '{variant}' object.");
            return null;
        }

        foreach (var prop in el.EnumerateObject())
        {
            if (!AllowedColorKeys.Contains(prop.Name))
            {
                errors.Add($"Unsupported color key '{variant}.{prop.Name}'.");
            }
        }

        var accent     = ReadOptionalString(el, "accent", errors) ?? "";
        var background = ReadOptionalString(el, "background", errors) ?? "";
        var foreground = ReadOptionalString(el, "foreground", errors) ?? "";
        return new ThemeColorSet(accent, background, foreground);
    }

    private static void ValidateColorSet(string variant, ThemeColorSet? set, List<string> errors)
    {
        if (set is null)
        {
            errors.Add($"Missing required '{variant}' object.");
            return;
        }

        var accentValid = TryNormalizeHex(set.Accent, requireOpaque: true, out _);
        if (!accentValid)
        {
            errors.Add($"{variant}.accent must be an opaque #RRGGBB or #FFRRGGBB hex color.");
        }

        var bgValid = TryNormalizeHex(set.Background, requireOpaque: true, out var bgNorm);
        if (!bgValid)
        {
            errors.Add($"{variant}.background must be an opaque #RRGGBB or #FFRRGGBB hex color.");
        }

        var fgValid = TryNormalizeHex(set.Foreground, requireOpaque: true, out var fgNorm);
        if (!fgValid)
        {
            errors.Add($"{variant}.foreground must be an opaque #RRGGBB or #FFRRGGBB hex color.");
        }

        if (bgValid && fgValid)
        {
            var bg   = ArgbColor.Parse(bgNorm);
            var fg   = ArgbColor.Parse(fgNorm);
            var absLc = Math.Abs(PerceptualColor.ComputeApcaLc(fg, bg));
            if (absLc < MinimumPairAbsLc)
            {
                errors.Add(
                    $"{variant}.foreground against {variant}.background has insufficient contrast (|Lc|={absLc:F1} < {MinimumPairAbsLc:F0}).");
            }
        }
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
}
