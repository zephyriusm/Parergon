namespace Parergon.App.Models.Appearance;

public enum ThemeSourceKind
{
    BuiltIn,
    User
}

/// <summary>主题浅色与暗色模式下的主强调色种子（#RRGGBB 或 #FFRRGGBB）。</summary>
public sealed record ThemeAccentPair(string Light, string Dark);

/// <summary>可选覆盖主题表面底色（均需为不透明 HEX 色值）。</summary>
public sealed record ThemeSurfacePalette(
    string? Window = null,
    string? Panel = null,
    string? Surface = null,
    string? Workspace = null,
    string? WorkspaceStage = null,
    string? Chrome = null,
    string? TabBar = null);

public sealed record ThemeSurfaceOverrides(
    ThemeSurfacePalette? Light = null,
    ThemeSurfacePalette? Dark = null);

public sealed record ThemeTokenOverrides(
    IReadOnlyDictionary<string, string>? Light = null,
    IReadOnlyDictionary<string, string>? Dark = null);

/// <summary>可选覆盖圆角与标准控件高度等界面度量参数。</summary>
public sealed record ThemeMetricOverrides(
    double? RadiusControl = null,
    double? RadiusLarge = null,
    double? ControlHeight = null);

/// <summary>Parergon 主题声明模型（formatVersion = 1）。</summary>
public sealed record ThemeDefinition
{
    public int FormatVersion { get; init; } = 1;
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Author { get; init; }
    public string? Description { get; init; }
    public ThemeSourceKind Source { get; init; } = ThemeSourceKind.User;
    public required ThemeAccentPair Accent { get; init; }
    public ThemeSurfaceOverrides? Surfaces { get; init; }
    public ThemeTokenOverrides? Tokens { get; init; }
    public ThemeMetricOverrides? Metrics { get; init; }
}

public sealed record ThemeValidationResult(bool IsValid, IReadOnlyList<string> Errors)
{
    public static readonly ThemeValidationResult Valid = new(true, Array.Empty<string>());
}

public sealed record ThemeImportResult(bool Success, ThemeDefinition? Theme, string? ErrorMessage);
