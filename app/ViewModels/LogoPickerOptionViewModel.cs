using Watermark.App.Models.Logos;

namespace Watermark.App.ViewModels;

/// <summary>
/// One logical LogoSource choice. The picker receives only registry identity
/// and display metadata; it never receives a file path.
/// </summary>
public sealed class LogoPickerOptionViewModel : ViewModelBase {
    public LogoPickerOptionViewModel(
        LogoSource source,
        string displayName,
        bool isAvailable = true) {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        DisplayName = string.IsNullOrWhiteSpace(displayName)
            ? throw new ArgumentException("A Logo picker option requires a display name.", nameof(displayName))
            : displayName;
        IsAvailable = isAvailable;
    }

    public LogoSource Source { get; }

    public string DisplayName { get; }

    public bool IsAvailable { get; }
}
