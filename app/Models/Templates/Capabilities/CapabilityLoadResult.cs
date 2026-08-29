namespace Watermark.App.Models.Templates.Capabilities;

public enum CapabilityLoadStatus {
    Success,
    FileMissing,
    InvalidJson,
    UnsupportedFormatVersion,
    ValidationFailed,
    ReadError,
}

public sealed record CapabilityValidationError(
    string Path,
    string Message,
    string? PropertyKey = null);

public sealed class CapabilityLoadResult {
    public required CapabilityLoadStatus Status { get; init; }

    public required string CapabilityPath { get; init; }

    public IReadOnlyList<CapabilityDefinition> Definitions { get; init; } = [];

    public IReadOnlyList<CapabilityValidationError> Errors { get; init; } = [];

    public bool IsSuccess => Status == CapabilityLoadStatus.Success;
}
