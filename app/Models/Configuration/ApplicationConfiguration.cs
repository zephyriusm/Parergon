using Parergon.App.Models.Appearance;
using Parergon.App.Models.Exporting;
using Parergon.App.Models.Native;

namespace Parergon.App.Models.Configuration;

/// <summary>Application-wide policy. New templates take their design from a starting layout, not from here.</summary>
public sealed record ApplicationConfiguration
{
    public int SchemaVersion
    {
        get;
        init;
    } = 1;

    public GlobalConfiguration Global
    {
        get;
        init;
    } = new();

    public ExportConfiguration Export
    {
        get;
        init;
    } = new();

    public AppearanceConfiguration Appearance
    {
        get;
        init;
    } = new();

    public UpdateConfiguration Update
    {
        get;
        init;
    } = new();
}

/// <summary>Studio 预览画布尺寸标注的繁杂度档位。</summary>
public enum AnnotationDensityLevel
{
    Off      = 0,
    Minimal  = 1,
    Standard = 2,
    Detailed = 3,
}

public sealed record GlobalConfiguration
{
    public bool CameraModelSymbols
    {
        get;
        init;
    }

    public AnnotationDensityLevel AnnotationDensity
    {
        get;
        init;
    } = AnnotationDensityLevel.Standard;

    /// <summary>隐蔽开发者模式开关：启用时应用每次启动默认开启 DEBUG 级别日志，并在顶栏显示 DEV 徽标。</summary>
    public bool DeveloperMode
    {
        get;
        init;
    }
}

public sealed record ExportConfiguration
{
    public string? DefaultOutputFolder
    {
        get;
        init;
    }

    public OutputFormatMode DefaultFormatMode
    {
        get;
        init;
    } = OutputFormatMode.Auto;

    public int DefaultJpegQuality
    {
        get;
        init;
    } = NativeRenderContract.DefaultJpegQuality;

    public bool AppendSuffix
    {
        get;
        init;
    } = true;

    public const string DefaultOutputSuffix = "_watermarked";

    public string OutputSuffix
    {
        get;
        init;
    } = DefaultOutputSuffix;

    public bool SkipExportDialog
    {
        get;
        init;
    }
}

/// <summary>持久化至 settings.json 的外观配置与用户导入的三色主题。</summary>
public sealed record AppearanceConfiguration
{
    public const int MaxCustomThemes = 50;

    public ApplicationTheme Mode
    {
        get;
        init;
    } = ApplicationTheme.Dark;

    public string ActiveThemeId
    {
        get;
        init;
    } = BuiltInThemes.DefaultThemeId;

    public IReadOnlyList<StoredCustomTheme> CustomThemes
    {
        get;
        init;
    } = [];
}

/// <summary>存储在 settings.json appearance.customThemes 中的单个用户三色主题。</summary>
public sealed record StoredCustomTheme
{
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

    public ThemeDefinition ToDefinition() => new()
    {
        FormatVersion = ThemeDefinition.CurrentFormatVersion,
        Id            = Id,
        Name          = Name,
        Author        = Author,
        Description   = Description,
        Source        = ThemeSourceKind.User,
        Light         = Light,
        Dark          = Dark,
    };

    public static StoredCustomTheme FromDefinition(ThemeDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new StoredCustomTheme
        {
            Id          = definition.Id,
            Name        = definition.Name,
            Author      = definition.Author,
            Description = definition.Description,
            Light       = definition.Light,
            Dark        = definition.Dark,
        };
    }
}

/// <summary>持久化至 settings.json update 节点的应用升级偏好配置。</summary>
public sealed record UpdateConfiguration
{
    public bool AutoCheck
    {
        get;
        init;
    }

    public string? SkippedVersion
    {
        get;
        init;
    }

    public string? MirrorPrefix
    {
        get;
        init;
    }
}
