namespace Parergon.App.Models.Configuration;

/// <summary>Application-wide policy. New templates take their design from a starting layout, not from here.</summary>
public sealed record ApplicationConfiguration {
    public int SchemaVersion { get; init; } = 1;

    public GlobalConfiguration Global { get; init; } = new();
}

public sealed record GlobalConfiguration {
    public bool CameraModelSymbols { get; init; }
}
