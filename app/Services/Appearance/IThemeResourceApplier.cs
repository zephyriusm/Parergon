using Parergon.App.Models.Appearance;

namespace Parergon.App.Services.Appearance;

/// <summary>将主题定义与明暗模式注入具体 UI 框架资源树的适配抽象。</summary>
public interface IThemeResourceApplier
{
    /// <summary>应用指定主题定义与明暗模式。</summary>
    void Apply(ThemeDefinition theme, ApplicationTheme mode);
}
