using Parergon.App.Models.Templates;

namespace Parergon.App.Models.Configuration;

/// <summary>Application-wide policy and inheritable template defaults.</summary>
public sealed record ApplicationConfiguration {
    public int SchemaVersion { get; init; } = 1;

    public GlobalConfiguration Global { get; init; } = new();

    public TemplateDefaults TemplateDefaults { get; init; } = new();
}

public sealed record GlobalConfiguration {
    public bool CameraModelSymbols { get; init; }
}

public sealed record TemplateDefaults {
    public decimal BorderPercent { get; init; }

    public ArgbColor BorderColor { get; init; } = new(255, 255, 255, 255);

    public TemplateBackgroundSettings Background { get; init; } = new();

    public decimal BackgroundShadowPercent { get; init; } = 10m;

    public MetadataDefaultSettings MetadataDefaults { get; init; } = new();

    public InfoBarDefaults InfoBar { get; init; } = new();
}

public sealed record MetadataDefaultSettings {
    public MissingMetadataBehavior OnMissing { get; init; } = MissingMetadataBehavior.Hide;
}

public sealed record InfoBarDefaults {
    public ArgbColor? BackgroundColor { get; init; }

    public string? DefaultFontId { get; init; }

    public decimal ItemGapLogical { get; init; }

    public decimal RowGapLogical { get; init; }

    public decimal LogoBaseScale { get; init; } = 1m;

    public decimal LogoScalePercent { get; init; }

    public bool AutoForeground { get; init; }
}
