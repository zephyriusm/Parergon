using Parergon.App.Models.Appearance;

namespace Parergon.App.Services.Appearance;

/// <summary>内置只读摄影与装裱风格主题集合（统一采用强调色 / 背景 / 前景三色模型）。</summary>
public static class BuiltInThemes
{
    public const string DefaultThemeId  = ClassicThemeId;
    public const string ClassicThemeId  = "builtin.classic";
    public const string ObsidianThemeId = "builtin.obsidian";
    public const string AmberThemeId    = "builtin.amber";
    public const string SlateThemeId    = "builtin.slate";
    public const string CrimsonThemeId  = "builtin.crimson";

    public static IReadOnlyList<ThemeDefinition> All
    {
        get;
    } = Array.AsReadOnly(new[]
    {
        new ThemeDefinition
        {
            Id          = ClassicThemeId,
            Name        = "Classic Blue",
            Author      = "Parergon",
            Description = "Semi blue interface accent paired with hue-free neutral darkroom surfaces.",
            Source      = ThemeSourceKind.BuiltIn,
            Light       = new ThemeColorSet(Accent: "#0064FA", Background: "#FFFFFF", Foreground: "#1C1F23"),
            Dark        = new ThemeColorSet(Accent: "#2575F0", Background: "#232429", Foreground: "#F4F5F7"),
        },
        new ThemeDefinition
        {
            Id          = ObsidianThemeId,
            Name        = "Obsidian Monochrome",
            Author      = "Parergon",
            Description = "Neutral gallery monochrome with zero color cast for critical photo framing.",
            Source      = ThemeSourceKind.BuiltIn,
            Light       = new ThemeColorSet(Accent: "#18181B", Background: "#FFFFFF", Foreground: "#18181B"),
            Dark        = new ThemeColorSet(Accent: "#E4E4E7", Background: "#202126", Foreground: "#F4F4F5"),
        },
        new ThemeDefinition
        {
            Id          = AmberThemeId,
            Name        = "Darkroom Amber",
            Author      = "Parergon",
            Description = "Warm safelight and brass lens dial accent.",
            Source      = ThemeSourceKind.BuiltIn,
            Light       = new ThemeColorSet(Accent: "#B45309", Background: "#FAF9F6", Foreground: "#1F1D1A"),
            Dark        = new ThemeColorSet(Accent: "#F2B749", Background: "#23211E", Foreground: "#F5F2EC"),
        },
        new ThemeDefinition
        {
            Id          = SlateThemeId,
            Name        = "Blue Hour Slate",
            Author      = "Parergon",
            Description = "Low-saturation steel cyan for calm darkroom precision.",
            Source      = ThemeSourceKind.BuiltIn,
            Light       = new ThemeColorSet(Accent: "#1E5A7A", Background: "#F8FAFC", Foreground: "#182026"),
            Dark        = new ThemeColorSet(Accent: "#2B7CA6", Background: "#1F2429", Foreground: "#EEF2F6"),
        },
        new ThemeDefinition
        {
            Id          = CrimsonThemeId,
            Name        = "Film Crimson",
            Author      = "Parergon",
            Description = "Classic camera red-dot and seal stamp accent.",
            Source      = ThemeSourceKind.BuiltIn,
            Light       = new ThemeColorSet(Accent: "#B92B27", Background: "#FFFFFF", Foreground: "#1C1917"),
            Dark        = new ThemeColorSet(Accent: "#C93B35", Background: "#242122", Foreground: "#F5F3F2"),
        },
    });
}
