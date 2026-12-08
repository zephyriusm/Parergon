using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Configuration;
using Parergon.App.Models.Templates;
using Parergon.App.Services;
using Parergon.App.Services.Configuration;

namespace Parergon.App.Services.Appearance;

public enum ApplicationTheme
{
    Dark,
    Light
}

public interface IThemeService
{
    event EventHandler? ThemeChanged;

    ApplicationTheme Theme
    {
        get;
    }

    string ActiveThemeId
    {
        get;
    }

    ThemeDefinition ActiveTheme
    {
        get;
    }

    IReadOnlyList<ThemeDefinition> AvailableThemes
    {
        get;
    }

    void Initialize();

    void SetTheme(ApplicationTheme theme);

    bool SetActiveTheme(string themeId);

    ThemeImportResult ImportThemeFromFile(string sourceFilePath, bool activate = true);

    void ExportThemeToFile(string themeId, string destinationFilePath);

    bool DeleteUserTheme(string themeId);

    void ResetToDefault();
}

/// <summary>统一基于 settings.json 持久化外观设置与用户三色主题，并通过 PerceptualColor (OKLCH + APCA) 实时热注入全站语义色。</summary>
public sealed class ThemeService : IThemeService
{
    public const ApplicationTheme DefaultTheme = ApplicationTheme.Dark;

    private readonly ApplicationConfigurationService _configuration;
    private          ResourceDictionary?             _appliedResources;

    public ThemeService(ApplicationConfigurationService configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _configuration = configuration;
    }

    public static ThemeService CreateInMemory() =>
        new(new ApplicationConfigurationService(null, null));

    public event EventHandler? ThemeChanged;

    public ApplicationTheme Theme => _configuration.Configuration.Appearance.Mode;

    public ThemeDefinition ActiveTheme =>
        ResolveThemeById(_configuration.Configuration.Appearance.ActiveThemeId)
        ?? ResolveThemeById(BuiltInThemes.DefaultThemeId)!;

    public string ActiveThemeId => ActiveTheme.Id;

    public IReadOnlyList<ThemeDefinition> AvailableThemes =>
    [
        .. BuiltInThemes.All,
        .. _configuration.Configuration.Appearance.CustomThemes
            .Select(item => item.ToDefinition())
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase),
    ];

    public void Initialize() => Apply();

    public void SetTheme(ApplicationTheme theme)
    {
        if (Theme == theme)
        {
            return;
        }

        _configuration.SetAppearanceMode(theme);
        Apply();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool SetActiveTheme(string themeId)
    {
        if (string.IsNullOrWhiteSpace(themeId))
        {
            return false;
        }

        var target = ResolveThemeById(themeId.Trim());
        if (target is null)
        {
            return false;
        }

        if (string.Equals(ActiveThemeId, target.Id, StringComparison.Ordinal))
        {
            return true;
        }

        _configuration.SetActiveThemeId(target.Id);
        Apply();
        ThemeChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public ThemeImportResult ImportThemeFromFile(string sourceFilePath, bool activate = true)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            return new ThemeImportResult(false, null, "Selected theme file does not exist.");
        }

        try
        {
            var info = new FileInfo(sourceFilePath);
            if (info.Length > ThemeSerializer.MaxFileSizeBytes)
            {
                return new ThemeImportResult(false, null,
                    $"Theme file exceeds maximum size of {ThemeSerializer.MaxFileSizeBytes / 1024} KB.");
            }

            var text   = File.ReadAllText(sourceFilePath);
            var parsed = ThemeSerializer.ParseAndValidate(text, allowBuiltInPrefix: false);
            if (!parsed.Success || parsed.Theme is null)
            {
                return parsed;
            }

            var imported = parsed.Theme with { Source = ThemeSourceKind.User };
            _configuration.UpsertCustomTheme(imported, activate);
            if (activate)
            {
                Apply();
            }

            ThemeChanged?.Invoke(this, EventArgs.Empty);
            return new ThemeImportResult(true, imported, null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or InvalidOperationException)
        {
            return new ThemeImportResult(false, null, exception.Message);
        }
    }

    public void ExportThemeToFile(string themeId, string destinationFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationFilePath);
        var source = ResolveThemeById(themeId)
                     ?? throw new InvalidOperationException($"Theme '{themeId}' was not found.");
        var prepared = ThemeSerializer.PrepareForExport(source);
        var json     = ThemeSerializer.Serialize(prepared);
        AtomicFileWriter.WriteText(destinationFilePath, json, AtomicFileWriteOptions.OverwriteReplace);
    }

    public bool DeleteUserTheme(string themeId)
    {
        if (string.IsNullOrWhiteSpace(themeId))
        {
            return false;
        }

        var wasActive = string.Equals(ActiveThemeId, themeId.Trim(), StringComparison.Ordinal);
        if (!_configuration.RemoveCustomTheme(themeId, BuiltInThemes.DefaultThemeId))
        {
            return false;
        }

        if (wasActive)
        {
            Apply();
        }

        ThemeChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public void ResetToDefault()
    {
        var changed = Theme != DefaultTheme ||
                      !string.Equals(ActiveThemeId, BuiltInThemes.DefaultThemeId, StringComparison.Ordinal);
        _configuration.ResetAppearance();
        Apply();
        if (changed)
        {
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>根据主题三色种子（accent / background / foreground）派生全站表面、层级文字与双角色强调色。</summary>
    public static DerivedThemePalette BuildPalette(ThemeDefinition theme, ApplicationTheme mode)
    {
        ArgumentNullException.ThrowIfNull(theme);
        var isLight = mode == ApplicationTheme.Light;
        var colors  = isLight ? theme.Light : theme.Dark;

        var defaultBg     = isLight ? new ArgbColor(255, 255, 255, 255) : new ArgbColor(255, 35, 36, 41);
        var defaultFg     = isLight ? new ArgbColor(255, 28, 31, 35) : new ArgbColor(255, 244, 245, 247);
        var defaultAccent = isLight ? new ArgbColor(255, 0, 100, 250) : new ArgbColor(255, 37, 117, 240);

        var bg = ThemeSerializer.TryParseArgb(colors.Background, out var parsedBg) ? parsedBg : defaultBg;
        var fg = ThemeSerializer.TryParseArgb(colors.Foreground, out var parsedFg) ? parsedFg : defaultFg;
        var accentSeed = ThemeSerializer.TryParseArgb(colors.Accent, out var parsedAccent)
            ? parsedAccent
            : defaultAccent;

        var bgLch     = PerceptualColor.FromArgb(bg);
        var isBgLight = bgLch.L > 0.5d;

        // 1. 中性表面层（沿背景亮度轴阶梯展开，保持原色温）
        var backgroundSurface        = bg;
        var backgroundPanel          = bg;
        var backgroundWindow         = bg;
        var backgroundTabBar         = ShiftSurfaceLightness(bg, -0.025d);
        var backgroundChrome         = ShiftSurfaceLightness(bg, -0.050d);
        var backgroundWorkspace      = ShiftSurfaceLightness(bg, isBgLight ? -0.040d : -0.035d);
        var backgroundWorkspaceStage = ShiftSurfaceLightness(bg, isBgLight ? -0.075d : -0.060d);
        var backgroundMuted          = ShiftSurfaceLightness(bg, isBgLight ? -0.045d : +0.055d);
        var interactionHover         = ShiftSurfaceLightness(bg, isBgLight ? -0.080d : +0.095d);
        var interactionPressed       = ShiftSurfaceLightness(bg, isBgLight ? -0.115d : +0.135d);
        var disabledSurface          = ShiftSurfaceLightness(bg, isBgLight ? -0.035d : +0.035d);

        // 2. 分割线、边框与四级文字层级（OKLab 无色偏混合）
        var divider        = PerceptualColor.BlendOklab(bg, fg, isBgLight ? 0.12d : 0.14d);
        var borderDefault  = PerceptualColor.BlendOklab(bg, fg, isBgLight ? 0.16d : 0.18d);
        var borderStrong   = PerceptualColor.BlendOklab(bg, fg, isBgLight ? 0.28d : 0.30d);
        var borderEmphasis = PerceptualColor.BlendOklab(bg, fg, isBgLight ? 0.42d : 0.44d);
        var borderDisabled = PerceptualColor.BlendOklab(bg, fg, 0.10d);

        var textPrimary   = fg;
        var textSecondary = PerceptualColor.BlendOklab(fg, bg, 0.30d);
        var textTertiary  = PerceptualColor.BlendOklab(fg, bg, 0.48d);
        var textDisabled  = PerceptualColor.BlendOklab(fg, bg, 0.62d);

        // 3. 角色 A：实心 CTA 填色（保留饱满主色 + 高对比前后景）
        var (accentDefault, accentFg) = PerceptualColor.EnsureReadableSolidAccent(accentSeed, 60.0d);
        var accentHover   = DeriveInteractiveFill(accentDefault, accentFg, hover: true);
        var accentPressed = DeriveInteractiveFill(accentDefault, accentFg, hover: false);

        // 4. 角色 B：柔和选中底（以轨道 BackgroundMuted 为参照）+ 细描边 + 独立高亮文字
        var       seedLch      = PerceptualColor.FromArgb(accentSeed);
        var       isMonochrome = seedLch.C < 0.03d;
        ArgbColor accentSoft;
        ArgbColor accentSoftHover;
        ArgbColor accentSoftBorder;
        if (isMonochrome)
        {
            accentSoft =
                PerceptualColor.DeriveSoftSurface(accentSeed, backgroundMuted, isBgLight ? 0.095d : 0.110d, 0.010d);
            accentSoftHover =
                PerceptualColor.DeriveSoftSurface(accentSeed, backgroundMuted, isBgLight ? 0.135d : 0.155d, 0.010d);
            accentSoftBorder = PerceptualColor.BlendOklab(backgroundMuted, fg, 0.36d);
        }
        else
        {
            accentSoft =
                PerceptualColor.DeriveSoftSurface(accentSeed, backgroundMuted, isBgLight ? 0.055d : 0.065d, 0.085d);
            accentSoftHover =
                PerceptualColor.DeriveSoftSurface(accentSeed, backgroundMuted, isBgLight ? 0.095d : 0.105d, 0.100d);
            accentSoftBorder =
                PerceptualColor.DeriveSoftSurface(accentSeed, backgroundMuted, isBgLight ? 0.180d : 0.200d, 0.150d);
        }

        // 高亮文字同时在 AccentSoft 胶囊底与 BackgroundSurface 主面板底上满足可读性。
        var accentText = PerceptualColor.AdjustLightnessForContrast(accentSeed, accentSoft, 62.0d);
        if (Math.Abs(PerceptualColor.ComputeApcaLc(accentText, backgroundSurface)) < 58.0d)
        {
            accentText = PerceptualColor.AdjustLightnessForContrast(accentText, backgroundSurface, 60.0d);
        }

        // 5. 四态中性表面（空闲 / 悬停 / 按下 / 不可用）与实心强调色底上的反色嵌套元素色
        var stateIdle             = PerceptualColor.BlendOklab(bg, fg, 0.04d);
        var stateHover            = PerceptualColor.BlendOklab(bg, fg, 0.09d);
        var statePressed          = PerceptualColor.BlendOklab(bg, fg, 0.13d);
        var stateDisabled         = PerceptualColor.BlendOklab(bg, fg, 0.02d);
        var accentOnSurfaceBadge  = new ArgbColor(51, accentFg.Red, accentFg.Green, accentFg.Blue);
        var accentOnSurfaceBorder = new ArgbColor(89, accentFg.Red, accentFg.Green, accentFg.Blue);
        var accentOnSurfaceRing   = new ArgbColor(166, accentFg.Red, accentFg.Green, accentFg.Blue);
        var annotation            = DeriveAnnotationPaletteCore(bg, fg, accentSeed, backgroundWorkspace);

        return new DerivedThemePalette(
            BackgroundWindow: backgroundWindow,
            BackgroundPanel: backgroundPanel,
            BackgroundSurface: backgroundSurface,
            BackgroundWorkspace: backgroundWorkspace,
            BackgroundWorkspaceStage: backgroundWorkspaceStage,
            BackgroundChrome: backgroundChrome,
            BackgroundTabBar: backgroundTabBar,
            BackgroundMuted: backgroundMuted,
            TextPrimary: textPrimary,
            TextSecondary: textSecondary,
            TextTertiary: textTertiary,
            TextDisabled: textDisabled,
            BorderDefault: borderDefault,
            BorderStrong: borderStrong,
            BorderEmphasis: borderEmphasis,
            BorderDisabled: borderDisabled,
            Divider: divider,
            InteractionHover: interactionHover,
            InteractionPressed: interactionPressed,
            DisabledSurface: disabledSurface,
            AccentDefault: accentDefault,
            AccentHover: accentHover,
            AccentPressed: accentPressed,
            AccentForeground: accentFg,
            AccentSoft: accentSoft,
            AccentSoftHover: accentSoftHover,
            AccentSoftBorder: accentSoftBorder,
            AccentText: accentText,
            StateIdle: stateIdle,
            StateHover: stateHover,
            StatePressed: statePressed,
            StateDisabled: stateDisabled,
            AccentOnSurfaceBadge: accentOnSurfaceBadge,
            AccentOnSurfaceBorder: accentOnSurfaceBorder,
            AccentOnSurfaceRing: accentOnSurfaceRing,
            Annotation: annotation);
    }

    /// <summary>由三色种子与深浅模式统一派生画布尺寸标注层语义色板（零硬编码，兼容内置及自定义主题）。</summary>
    public static AnnotationColorPalette DeriveAnnotationPalette(ThemeColorSet colors, bool isDark)
    {
        ArgumentNullException.ThrowIfNull(colors);
        var defaultBg     = isDark ? new ArgbColor(255, 35, 36, 41) : new ArgbColor(255, 255, 255, 255);
        var defaultFg     = isDark ? new ArgbColor(255, 244, 245, 247) : new ArgbColor(255, 28, 31, 35);
        var defaultAccent = isDark ? new ArgbColor(255, 37, 117, 240) : new ArgbColor(255, 0, 100, 250);

        var bg = ThemeSerializer.TryParseArgb(colors.Background, out var parsedBg) ? parsedBg : defaultBg;
        var fg = ThemeSerializer.TryParseArgb(colors.Foreground, out var parsedFg) ? parsedFg : defaultFg;
        var accentSeed = ThemeSerializer.TryParseArgb(colors.Accent, out var parsedAccent)
            ? parsedAccent
            : defaultAccent;
        var isBgLight = PerceptualColor.FromArgb(bg).L > 0.5d;
        var workspace = ShiftSurfaceLightness(bg, isBgLight ? -0.040d : -0.035d);
        return DeriveAnnotationPaletteCore(bg, fg, accentSeed, workspace);
    }

    private static AnnotationColorPalette DeriveAnnotationPaletteCore(
        ArgbColor bg,
        ArgbColor fg,
        ArgbColor accentSeed,
        ArgbColor workspaceBg)
    {
        var seedLch = PerceptualColor.FromArgb(accentSeed);
        // 选框线需在照片、纯白信息栏及纯黑信息栏上同时可见，将 OKLCH 亮度钳位至中间调并在双极背景上保底。
        var selectionLch = seedLch.C < 0.03d
            ? new OklchColor(0.58d, seedLch.C, seedLch.H)
            : new OklchColor(Math.Clamp(seedLch.L, 0.52d, 0.62d), seedLch.C, seedLch.H);
        var selectionRgb = PerceptualColor.ToArgb(selectionLch, 255);
        var pureBlack    = new ArgbColor(255, 0, 0, 0);
        var pureWhite    = new ArgbColor(255, 255, 255, 255);
        if (Math.Abs(PerceptualColor.ComputeApcaLc(selectionRgb, pureBlack)) < 32.0d)
        {
            selectionRgb = PerceptualColor.AdjustLightnessForContrast(selectionRgb, pureBlack, 32.0d);
        }
        else if (Math.Abs(PerceptualColor.ComputeApcaLc(selectionRgb, pureWhite)) < 38.0d)
        {
            selectionRgb = PerceptualColor.AdjustLightnessForContrast(selectionRgb, pureWhite, 38.0d);
        }

        var selectionLine   = new ArgbColor(242, selectionRgb.Red, selectionRgb.Green, selectionRgb.Blue);
        var penetratingLine = new ArgbColor(107, selectionRgb.Red, selectionRgb.Green, selectionRgb.Blue);

        // 外部主尺寸线贴合工作区底色，不足可读对比度时沿 OKLCH 亮度轴自适配调整。
        var primaryBase = Math.Abs(PerceptualColor.ComputeApcaLc(accentSeed, workspaceBg)) >= 45.0d
            ? accentSeed
            : PerceptualColor.AdjustLightnessForContrast(accentSeed, workspaceBg, 48.0d);
        var primaryLine   = new ArgbColor(235, primaryBase.Red, primaryBase.Green, primaryBase.Blue);
        var primaryCap    = new ArgbColor(255, primaryBase.Red, primaryBase.Green, primaryBase.Blue);
        var secondaryLine = new ArgbColor(122, fg.Red, fg.Green, fg.Blue);
        var extensionLine = new ArgbColor(66, fg.Red, fg.Green, fg.Blue);
        var isBgLight     = PerceptualColor.FromArgb(bg).L > 0.5d;
        var badgeFill     = isBgLight ? bg : ShiftSurfaceLightness(bg, +0.035d);
        badgeFill = new ArgbColor(255, badgeFill.Red, badgeFill.Green, badgeFill.Blue);
        var badgeBorder = PerceptualColor.BlendOklab(badgeFill, fg, isBgLight ? 0.18d : 0.20d);
        badgeBorder = new ArgbColor(255, badgeBorder.Red, badgeBorder.Green, badgeBorder.Blue);
        var badgeValueText = new ArgbColor(242, fg.Red, fg.Green, fg.Blue);
        var badgeUnitText  = new ArgbColor(128, fg.Red, fg.Green, fg.Blue);
        var handleFill     = new ArgbColor(255, 255, 255, 255);

        return new AnnotationColorPalette(
            SelectionLine: selectionLine,
            PenetratingLine: penetratingLine,
            PrimaryLine: primaryLine,
            PrimaryCap: primaryCap,
            SecondaryLine: secondaryLine,
            ExtensionLine: extensionLine,
            BadgeFill: badgeFill,
            BadgeBorder: badgeBorder,
            BadgeValueText: badgeValueText,
            BadgeUnitText: badgeUnitText,
            HandleFill: handleFill);
    }

    private static ArgbColor ShiftSurfaceLightness(ArgbColor color, double deltaL)
    {
        var lch = PerceptualColor.FromArgb(color);
        return PerceptualColor.ToArgb(new OklchColor(Math.Clamp(lch.L + deltaL, 0.03d, 0.99d), lch.C, lch.H),
            color.Alpha);
    }

    private static ArgbColor DeriveInteractiveFill(ArgbColor accent, ArgbColor fg, bool hover)
    {
        var    lch       = PerceptualColor.FromArgb(accent);
        var    isLightFg = PerceptualColor.FromArgb(fg).L > 0.5d;
        double delta;
        if (isLightFg)
        {
            // 极暗实心底（如曜石亮色 #18181B）微提亮；正常深/饱和底微压暗，确保白字始终锐利。
            delta = lch.L < 0.30d
                ? (hover ? +0.060d : +0.105d)
                : (hover ? -0.045d : -0.085d);
        }
        else
        {
            // 浅色实心底（如曜石暗色 #E4E4E7 或琥珀暗色 #F2B749）：过亮时微压暗，否则 Hover 提亮保持高黑字对比度。
            delta = lch.L > 0.85d
                ? (hover ? -0.050d : -0.095d)
                : (hover ? +0.040d : -0.035d);
        }

        var candidate = PerceptualColor.ToArgb(new OklchColor(Math.Clamp(lch.L + delta, 0.04d, 0.96d), lch.C, lch.H),
            accent.Alpha);
        if (Math.Abs(PerceptualColor.ComputeApcaLc(fg, candidate)) >= 55.0d)
        {
            return candidate;
        }

        var opposite = PerceptualColor.ToArgb(new OklchColor(Math.Clamp(lch.L - delta, 0.04d, 0.96d), lch.C, lch.H),
            accent.Alpha);
        return Math.Abs(PerceptualColor.ComputeApcaLc(fg, opposite)) >=
               Math.Abs(PerceptualColor.ComputeApcaLc(fg, candidate))
            ? opposite
            : candidate;
    }

    private ThemeDefinition? ResolveThemeById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var trimmed = id.Trim();
        return BuiltInThemes.All.FirstOrDefault(t => string.Equals(t.Id, trimmed, StringComparison.Ordinal))
               ?? _configuration.Configuration.Appearance.CustomThemes
                   .FirstOrDefault(t => string.Equals(t.Id, trimmed, StringComparison.Ordinal))
                   ?.ToDefinition();
    }

    private void Apply()
    {
        if (Application.Current is not { } application)
        {
            return;
        }

        application.RequestedThemeVariant = Theme == ApplicationTheme.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var nextResources = BuildDynamicResourceDictionary(ActiveTheme);
        if (_appliedResources is not null)
        {
            application.Resources.MergedDictionaries.Remove(_appliedResources);
        }

        application.Resources.MergedDictionaries.Add(nextResources);
        _appliedResources = nextResources;
    }

    private static ResourceDictionary BuildDynamicResourceDictionary(ThemeDefinition theme)
    {
        var root = new ResourceDictionary();
        root.ThemeDictionaries[ThemeVariant.Light] = BuildVariantResourceDictionary(theme, ApplicationTheme.Light);
        root.ThemeDictionaries[ThemeVariant.Dark]  = BuildVariantResourceDictionary(theme, ApplicationTheme.Dark);
        return root;
    }

    private static ResourceDictionary BuildVariantResourceDictionary(ThemeDefinition theme, ApplicationTheme mode)
    {
        var dict    = new ResourceDictionary();
        var palette = BuildPalette(theme, mode);

        void SetBrush(string key, ArgbColor color) =>
            dict[key] = new SolidColorBrush(Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue));

        // 表面与层级背景
        SetBrush("Brush.Background.Window", palette.BackgroundWindow);
        SetBrush("Brush.Background.Panel", palette.BackgroundPanel);
        SetBrush("Brush.Background.Surface", palette.BackgroundSurface);
        SetBrush("Brush.Background.Workspace", palette.BackgroundWorkspace);
        SetBrush("Brush.Background.WorkspaceStage", palette.BackgroundWorkspaceStage);
        SetBrush("Brush.Background.Chrome", palette.BackgroundChrome);
        SetBrush("Brush.Background.TabBar", palette.BackgroundTabBar);
        SetBrush("Brush.Background.Muted", palette.BackgroundMuted);
        SetBrush("Brush.Disabled.Surface", palette.DisabledSurface);
        SetBrush("Brush.Interaction.Hover", palette.InteractionHover);
        SetBrush("Brush.Interaction.Pressed", palette.InteractionPressed);
        SetBrush("Brush.Chrome.Hover", palette.InteractionHover);
        SetBrush("Brush.Chrome.Pressed", palette.InteractionPressed);

        // 文字与边框
        SetBrush("Brush.Text.Primary", palette.TextPrimary);
        SetBrush("Brush.Text.Secondary", palette.TextSecondary);
        SetBrush("Brush.Text.Tertiary", palette.TextTertiary);
        SetBrush("Brush.Text.Disabled", palette.TextDisabled);
        SetBrush("Brush.Border.Default", palette.BorderDefault);
        SetBrush("Brush.Border.Strong", palette.BorderStrong);
        SetBrush("Brush.Border.Window", palette.BorderDefault);
        SetBrush("Brush.Border.Emphasis", palette.BorderEmphasis);
        SetBrush("Brush.Border.Disabled", palette.BorderDisabled);
        SetBrush("Brush.Divider", palette.Divider);

        // 紧凑表单与提示条语义画刷
        var isBgLight    = PerceptualColor.FromArgb(palette.BackgroundSurface).L > 0.5d;
        var inputSurface = ShiftSurfaceLightness(palette.BackgroundSurface, isBgLight ? -0.030d : -0.045d);
        var inputBorder = new ArgbColor(isBgLight ? (byte)30 : (byte)20, palette.TextPrimary.Red,
            palette.TextPrimary.Green, palette.TextPrimary.Blue);
        var inputBorderHover = new ArgbColor(isBgLight ? (byte)70 : (byte)51, palette.TextPrimary.Red,
            palette.TextPrimary.Green, palette.TextPrimary.Blue);
        var inputAffix = new ArgbColor(isBgLight ? (byte)110 : (byte)97, palette.TextPrimary.Red,
            palette.TextPrimary.Green, palette.TextPrimary.Blue);
        var noticeSurface =
            new ArgbColor(12, palette.TextPrimary.Red, palette.TextPrimary.Green, palette.TextPrimary.Blue);
        SetBrush("Brush.Input.Surface", inputSurface);
        SetBrush("Brush.Input.Border", inputBorder);
        SetBrush("Brush.Input.BorderHover", inputBorderHover);
        SetBrush("Brush.Input.Affix", inputAffix);
        SetBrush("Brush.Notice.Surface", noticeSurface);

        // 双角色强调色与选中语义
        SetBrush("Brush.Accent.Default", palette.AccentDefault);
        SetBrush("Brush.Accent.Hover", palette.AccentHover);
        SetBrush("Brush.Accent.Pressed", palette.AccentPressed);
        SetBrush("Brush.Accent.Foreground", palette.AccentForeground);
        SetBrush("Brush.Accent.Soft", palette.AccentSoft);
        SetBrush("Brush.Accent.SoftHover", palette.AccentSoftHover);
        SetBrush("Brush.Accent.SoftBorder", palette.AccentSoftBorder);
        SetBrush("Brush.Accent.Text", palette.AccentText);
        SetBrush("Brush.Accent.OnSurfaceBadge", palette.AccentOnSurfaceBadge);
        SetBrush("Brush.Accent.OnSurfaceBorder", palette.AccentOnSurfaceBorder);
        SetBrush("Brush.Accent.OnSurfaceRing", palette.AccentOnSurfaceRing);
        SetBrush("Brush.State.Idle", palette.StateIdle);
        SetBrush("Brush.State.Hover", palette.StateHover);
        SetBrush("Brush.State.Pressed", palette.StatePressed);
        SetBrush("Brush.State.Disabled", palette.StateDisabled);
        SetBrush("Brush.Selection.Border", palette.AccentDefault);
        SetBrush("Brush.Selection.Surface", palette.AccentSoft);
        SetBrush("Brush.Interaction.Focus", palette.AccentSoft);

        // 画布尺寸标注层语义画刷
        SetBrush("Brush.Annotation.SelectionLine", palette.Annotation.SelectionLine);
        SetBrush("Brush.Annotation.PenetratingLine", palette.Annotation.PenetratingLine);
        SetBrush("Brush.Annotation.PrimaryLine", palette.Annotation.PrimaryLine);
        SetBrush("Brush.Annotation.PrimaryCap", palette.Annotation.PrimaryCap);
        SetBrush("Brush.Annotation.SecondaryLine", palette.Annotation.SecondaryLine);
        SetBrush("Brush.Annotation.ExtensionLine", palette.Annotation.ExtensionLine);
        SetBrush("Brush.Annotation.BadgeFill", palette.Annotation.BadgeFill);
        SetBrush("Brush.Annotation.BadgeBorder", palette.Annotation.BadgeBorder);
        SetBrush("Brush.Annotation.BadgeValueText", palette.Annotation.BadgeValueText);
        SetBrush("Brush.Annotation.BadgeUnitText", palette.Annotation.BadgeUnitText);
        SetBrush("Brush.Annotation.HandleFill", palette.Annotation.HandleFill);

        // 覆盖 Semi 全局主色与控件专属资源键，确保原生控件无默认蓝残留。
        SetBrush("SemiColorPrimary", palette.AccentDefault);
        SetBrush("SemiColorPrimaryPointerover", palette.AccentHover);
        SetBrush("SemiColorPrimaryActive", palette.AccentPressed);
        SetBrush("SemiColorPrimaryLight", palette.AccentSoft);
        SetBrush("SemiColorPrimaryLightPointerover", palette.AccentSoftHover);
        SetBrush("SemiColorPrimaryLightActive", palette.AccentSoftHover);
        SetBrush("SemiColorLink", palette.AccentText);
        SetBrush("SemiColorLinkPointerover", palette.AccentText);
        SetBrush("SemiColorLinkPressed", palette.AccentDefault);
        SetBrush("SemiColorLinkVisited", palette.AccentText);
        SetBrush("SemiColorFocusBorder", palette.AccentDefault);

        // Solid / Default Button
        SetBrush("ButtonSolidForeground", palette.AccentForeground);
        SetBrush("ButtonSolidPrimaryBackground", palette.AccentDefault);
        SetBrush("ButtonSolidPrimaryBorderBrush", palette.AccentDefault);
        SetBrush("ButtonSolidPrimaryPointeroverBackground", palette.AccentHover);
        SetBrush("ButtonSolidPrimaryPointeroverBorderBrush", palette.AccentHover);
        SetBrush("ButtonSolidPrimaryPressedBackground", palette.AccentPressed);
        SetBrush("ButtonSolidPrimaryPressedBorderBrush", palette.AccentPressed);
        SetBrush("ButtonSolidPrimaryPressedForeground", palette.AccentForeground);
        SetBrush("ButtonSolidDisabledBackground", palette.DisabledSurface);
        SetBrush("ButtonSolidDisabledBorderBrush", palette.BorderDisabled);
        SetBrush("ButtonSolidDisabledForeground", palette.TextDisabled);
        SetBrush("ButtonDefaultPrimaryForeground", palette.AccentText);

        // CheckBox
        SetBrush("CheckBoxCheckedDefaultBackground", palette.AccentDefault);
        SetBrush("CheckBoxCheckedDefaultBorderBrush", palette.AccentDefault);
        SetBrush("CheckBoxCheckedPointeroverBackground", palette.AccentHover);
        SetBrush("CheckBoxCheckedPointeroverBorderBrush", palette.AccentHover);
        SetBrush("CheckBoxCheckedPressedBackground", palette.AccentPressed);
        SetBrush("CheckBoxCheckedPressedBorderBrush", palette.AccentPressed);
        SetBrush("CheckBoxGlyphFill", palette.AccentForeground);
        SetBrush("CheckBoxPointeroverBorderBrush", palette.AccentDefault);
        SetBrush("CheckBoxPressedBorderBrush", palette.AccentPressed);
        SetBrush("CheckBoxDefaultBorderBrush", palette.BorderStrong);
        SetBrush("CheckBoxDefaultDisabledBackground", palette.DisabledSurface);
        SetBrush("CheckBoxDefaultDisabledBorderBrush", palette.BorderDisabled);
        SetBrush("CheckBoxCheckedDisabledBackground", palette.DisabledSurface);
        SetBrush("CheckBoxCheckedDisabledBorderBrush", palette.BorderDisabled);
        SetBrush("CheckBoxDisabledForeground", palette.TextDisabled);
        SetBrush("CheckBoxForeground", palette.TextPrimary);

        // TabItem
        SetBrush("TabItemLinePipeSelectedBackground", palette.AccentDefault);
        SetBrush("TabItemLinePipeBackground", palette.Divider);
        SetBrush("TabItemLinePipePointeroverBorderBrush", palette.AccentSoftBorder);
        SetBrush("TabItemLinePipePressedBorderBrush", palette.AccentDefault);
        SetBrush("TabItemLineHeaderForeground", palette.TextSecondary);
        SetBrush("TabItemLineHeaderPointeroverForeground", palette.TextPrimary);
        SetBrush("TabItemLineHeaderSelectedForeground", palette.TextPrimary);
        SetBrush("TabItemIconSelectedForeground", palette.AccentText);
        SetBrush("TabItemButtonHeaderSelectedForeground", palette.AccentText);
        SetBrush("TabItemButtonHeaderSelectedBackground", palette.AccentSoft);
        SetBrush("TabItemHeaderDisabledForeground", palette.TextDisabled);

        // Slider
        SetBrush("SliderTrackForeground", palette.AccentDefault);
        SetBrush("SliderTrackBackground", palette.BackgroundMuted);
        SetBrush("SliderThumbBackground", palette.BackgroundSurface);
        SetBrush("SliderThumbBorderBrush", palette.AccentDefault);
        SetBrush("SliderThumbPointeroverBorderBrush", palette.AccentHover);
        SetBrush("SliderThumbPressedBorderBrush", palette.AccentPressed);
        SetBrush("SliderTrackDisabledForeground", palette.TextDisabled);
        SetBrush("SliderTrackDisabledBackground", palette.DisabledSurface);
        SetBrush("SliderThumbDisabledBorderBrush", palette.BorderDisabled);
        SetBrush("SliderTickForeground", palette.TextTertiary);

        // ToggleSwitch（不覆盖 ToggleSwitchIndicatorBackground，保留白色滑块在未开启灰轨下的清晰对比）
        SetBrush("ToggleSwitchContainerCheckedDefaultBackground", palette.AccentDefault);
        SetBrush("ToggleSwitchContainerCheckedPointeroverBackground", palette.AccentHover);
        SetBrush("ToggleSwitchContainerCheckedPressedBackground", palette.AccentPressed);
        SetBrush("ToggleSwitchContainerCheckedForeground", palette.AccentForeground);
        SetBrush("ToggleSwitchContainerCheckedDisabledBackground", palette.DisabledSurface);
        SetBrush("ToggleSwitchContainerUnCheckedDefaultBackground", palette.BackgroundMuted);
        SetBrush("ToggleSwitchContainerUnCheckedPointeroverBackground", palette.InteractionHover);
        SetBrush("ToggleSwitchContainerUnCheckedPressedBackground", palette.InteractionPressed);
        SetBrush("ToggleSwitchContainerUnCheckedDisabledBackground", palette.DisabledSurface);
        SetBrush("ToggleSwitchContainerUnCheckedDisabledBorderBrush", palette.BorderDisabled);

        // ProgressBar
        SetBrush("ProgressBarPrimaryForeground", palette.AccentDefault);
        SetBrush("ProgressBarIndicatorBrush", palette.AccentDefault);
        SetBrush("ProgressBarBackground", palette.BackgroundMuted);
        SetBrush("ProgressBarTextForeground", palette.TextPrimary);

        // HyperlinkButton
        SetBrush("HyperlinkButtonForeground", palette.AccentText);
        SetBrush("HyperlinkButtonPointeroverForeground", palette.AccentText);
        SetBrush("HyperlinkButtonPressedForeground", palette.AccentDefault);
        SetBrush("HyperlinkButtonVisitedForeground", palette.AccentText);
        SetBrush("HyperlinkButtonDisabledForeground", palette.TextDisabled);

        // RadioButton
        SetBrush("RadioButtonCheckIconDefaultBackground", palette.AccentDefault);
        SetBrush("RadioButtonCheckIconDefaultBorderBrush", palette.AccentDefault);
        SetBrush("RadioButtonCheckIconPointeroverBackground", palette.AccentHover);
        SetBrush("RadioButtonCheckIconPointeroverBorderBrush", palette.AccentHover);
        SetBrush("RadioButtonCheckIconPressedBackground", palette.AccentPressed);
        SetBrush("RadioButtonCheckIconPressedBorderBrush", palette.AccentPressed);
        SetBrush("RadioButtonCheckGlyphFill", palette.AccentForeground);
        SetBrush("RadioButtonButtonCheckedBackground", palette.AccentDefault);
        SetBrush("RadioButtonButtonCheckedForeground", palette.AccentForeground);
        SetBrush("RadioButtonForeground", palette.TextPrimary);
        SetBrush("RadioButtonDisabledForeground", palette.TextDisabled);

        // TextBox / ComboBox / ListBox 焦点与选区及弹层/下拉图标别名
        SetBrush("TextBoxFocusBorderBrush", palette.AccentDefault);
        SetBrush("TextBoxSelectionBackground", palette.AccentSoft);
        SetBrush("TextBoxSelectionForeground", palette.TextPrimary);
        SetBrush("ComboBoxSelectorFocusBorderBrush", palette.AccentDefault);
        SetBrush("ComboBoxSelectorBorderedFocusBorderBrush", palette.AccentDefault);
        SetBrush("ComboBoxItemSelectedBackground", palette.AccentSoft);
        SetBrush("ComboBoxItemSelectedPointeroverBackground", palette.AccentSoftHover);
        SetBrush("ComboBoxItemSelectedForeground", palette.AccentText);
        SetBrush("ComboBoxIconDefaultForeground", palette.TextSecondary);
        SetBrush("ComboBoxIconPointeroverForeground", palette.TextPrimary);
        SetBrush("ComboBoxIconPressedForeground", palette.TextPrimary);
        SetBrush("ComboBoxIconFocusForeground", palette.TextPrimary);
        SetBrush("ComboBoxIconDisabledForeground", palette.TextDisabled);
        SetBrush("ComboBoxPopupBorderBrush", palette.BorderDefault);
        SetBrush("FlyoutBorderBrush", palette.BorderDefault);
        SetBrush("MenuFlyoutBorderBrush", palette.BorderDefault);
        SetBrush("ListBoxItemSelectedBackground", palette.AccentSoft);
        SetBrush("ListBoxItemSelectedPointeroverBackground", palette.AccentSoftHover);
        SetBrush("ListBoxItemSelectedForeground", palette.AccentText);

        return dict;
    }
}

public readonly record struct DerivedThemePalette(
    ArgbColor BackgroundWindow,
    ArgbColor BackgroundPanel,
    ArgbColor BackgroundSurface,
    ArgbColor BackgroundWorkspace,
    ArgbColor BackgroundWorkspaceStage,
    ArgbColor BackgroundChrome,
    ArgbColor BackgroundTabBar,
    ArgbColor BackgroundMuted,
    ArgbColor TextPrimary,
    ArgbColor TextSecondary,
    ArgbColor TextTertiary,
    ArgbColor TextDisabled,
    ArgbColor BorderDefault,
    ArgbColor BorderStrong,
    ArgbColor BorderEmphasis,
    ArgbColor BorderDisabled,
    ArgbColor Divider,
    ArgbColor InteractionHover,
    ArgbColor InteractionPressed,
    ArgbColor DisabledSurface,
    ArgbColor AccentDefault,
    ArgbColor AccentHover,
    ArgbColor AccentPressed,
    ArgbColor AccentForeground,
    ArgbColor AccentSoft,
    ArgbColor AccentSoftHover,
    ArgbColor AccentSoftBorder,
    ArgbColor AccentText,
    ArgbColor StateIdle,
    ArgbColor StateHover,
    ArgbColor StatePressed,
    ArgbColor StateDisabled,
    ArgbColor AccentOnSurfaceBadge,
    ArgbColor AccentOnSurfaceBorder,
    ArgbColor AccentOnSurfaceRing,
    AnnotationColorPalette Annotation);

/// <summary>由当前主题三色种子统一派生的画布尺寸标注语义色板。</summary>
public readonly record struct AnnotationColorPalette(
    ArgbColor SelectionLine,
    ArgbColor PenetratingLine,
    ArgbColor PrimaryLine,
    ArgbColor PrimaryCap,
    ArgbColor SecondaryLine,
    ArgbColor ExtensionLine,
    ArgbColor BadgeFill,
    ArgbColor BadgeBorder,
    ArgbColor BadgeValueText,
    ArgbColor BadgeUnitText,
    ArgbColor HandleFill);
