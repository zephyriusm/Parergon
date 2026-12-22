using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Parergon.App.Models.Appearance;
using Parergon.App.Models.Templates;
using Parergon.App.Services.Appearance;

namespace Parergon.App.Themes;

/// <summary>基于 Avalonia <see cref="ResourceDictionary"/> 的主题语义画刷与控件资源注入实现。</summary>
public sealed class AvaloniaThemeResourceApplier : IThemeResourceApplier
{
    private ResourceDictionary? _appliedResources;

    public void Apply(ThemeDefinition theme, ApplicationTheme mode)
    {
        ArgumentNullException.ThrowIfNull(theme);
        if (Application.Current is not { } application)
        {
            return;
        }

        application.RequestedThemeVariant = mode == ApplicationTheme.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var nextResources = BuildDynamicResourceDictionary(theme);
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
        var palette = ThemeService.BuildPalette(theme, mode);

        void SetBrush(string key, ArgbColor color) =>
            dict[key] = new SolidColorBrush(Color.FromArgb(color.Alpha, color.Red, color.Green, color.Blue));

        // 表面与层级背景
        SetBrush("Brush.Background.Window", palette.BackgroundWindow);
        SetBrush("Brush.Background.Panel", palette.BackgroundPanel);
        SetBrush("Brush.Background.Surface", palette.BackgroundSurface);
        SetBrush("Brush.Background.Workspace", palette.BackgroundWorkspace);
        SetBrush("Brush.Background.WorkspaceStage", palette.BackgroundWorkspaceStage);
        SetBrush("Brush.Crop.Stage", palette.CropStage);
        SetBrush("Brush.Crop.ImageBoundary", palette.CropImageBoundary);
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
        var isBgLight = PerceptualColor.FromArgb(palette.BackgroundSurface).L > 0.5d;
        var inputSurface =
            ThemeService.ShiftSurfaceLightness(palette.BackgroundSurface, isBgLight ? -0.030d : -0.045d);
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
