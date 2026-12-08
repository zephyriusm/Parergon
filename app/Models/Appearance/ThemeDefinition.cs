namespace Parergon.App.Models.Appearance;

/// <summary>应用程序外观主题模式。</summary>
public enum ApplicationTheme
{
    Dark,
    Light
}

public enum ThemeSourceKind
{
    BuiltIn,
    User
}

/// <summary>单明暗模式下的核心三色种子：强调色、背景、前景（均为不透明 #RRGGBB 或 #FFRRGGBB）。</summary>
public sealed record ThemeColorSet(
    string Accent,
    string Background,
    string Foreground);

/// <summary>Parergon 三色主题声明模型（formatVersion = 1）。</summary>
public sealed record ThemeDefinition
{
    public const int CurrentFormatVersion = 1;

    public int FormatVersion
    {
        get;
        init;
    } = CurrentFormatVersion;

    public required string Id
    {
        get;
        init;
    }

    public required string Name
    {
        get;
        init;
    }

    public string? Author
    {
        get;
        init;
    }

    public string? Description
    {
        get;
        init;
    }

    public ThemeSourceKind Source
    {
        get;
        init;
    } = ThemeSourceKind.User;

    public required ThemeColorSet Light
    {
        get;
        init;
    }

    public required ThemeColorSet Dark
    {
        get;
        init;
    }
}

public sealed record ThemeValidationResult(bool IsValid, IReadOnlyList<string> Errors)
{
    public static readonly ThemeValidationResult Valid = new(true, Array.Empty<string>());
}

public sealed record ThemeImportResult(bool Success, ThemeDefinition? Theme, string? ErrorMessage);
