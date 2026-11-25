using Parergon.App.Models.Appearance;

namespace Parergon.App.Services.Appearance;

/// <summary>内置只读摄影与装裱风格主题集合。</summary>
public static class BuiltInThemes
{
    public const string DefaultThemeId  = "builtin.obsidian";
    public const string AmberThemeId    = "builtin.amber";
    public const string SlateThemeId    = "builtin.slate";
    public const string CrimsonThemeId  = "builtin.crimson";
    public const string ClassicThemeId  = "builtin.classic";

    public static IReadOnlyList<ThemeDefinition> All
    {
        get;
    } = Array.AsReadOnly(new[]
    {
        new ThemeDefinition
        {
            Id          = DefaultThemeId,
            Name        = "Obsidian Monochrome",
            Author      = "Parergon",
            Description = "Neutral gallery monochrome with zero color cast for critical photo framing.",
            Source      = ThemeSourceKind.BuiltIn,
            Accent      = new ThemeAccentPair("#18181B", "#E4E4E7"),
        },
        new ThemeDefinition
        {
            Id          = AmberThemeId,
            Name        = "Darkroom Amber",
            Author      = "Parergon",
            Description = "Warm safelight and brass lens dial accent.",
            Source      = ThemeSourceKind.BuiltIn,
            Accent      = new ThemeAccentPair("#A86218", "#E29D48"),
        },
        new ThemeDefinition
        {
            Id          = SlateThemeId,
            Name        = "Blue Hour Slate",
            Author      = "Parergon",
            Description = "Low-saturation steel cyan for calm darkroom precision.",
            Source      = ThemeSourceKind.BuiltIn,
            Accent      = new ThemeAccentPair("#2D5E7B", "#6BA6C9"),
        },
        new ThemeDefinition
        {
            Id          = CrimsonThemeId,
            Name        = "Film Crimson",
            Author      = "Parergon",
            Description = "Classic camera red-dot and seal stamp accent.",
            Source      = ThemeSourceKind.BuiltIn,
            Accent      = new ThemeAccentPair("#B5332D", "#E56962"),
        },
        new ThemeDefinition
        {
            Id          = ClassicThemeId,
            Name        = "Classic Blue",
            Author      = "Parergon",
            Description = "Standard crisp cobalt interface accent.",
            Source      = ThemeSourceKind.BuiltIn,
            Accent      = new ThemeAccentPair("#0064FA", "#5CA5FF"),
        },
    });
}
