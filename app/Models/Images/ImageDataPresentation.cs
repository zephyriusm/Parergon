namespace Parergon.App.Models.Images;

/// <summary>
/// One stable label/value row in the Image Data inspector section. Value is
/// the canonical single-line text used for copying; PrimaryValue and optional
/// SecondaryValue control only the visual layout.
/// </summary>
public sealed record ImageDataField(
    string Label,
    string Value,
    string PrimaryValue,
    string? SecondaryValue)
{
    public ImageDataField(string label, string value)
        : this(label, value, value, null)
    {
    }

    public bool HasSecondaryValue => !string.IsNullOrEmpty(SecondaryValue);

    public bool IsMissing => Value == "—";

    public bool WrapValue
    {
        get;
        init;
    }

    public bool IsReadOnly
    {
        get;
        init;
    }
}

/// <summary>
/// Complete presentation state for one loaded source image.
/// </summary>
public sealed record ImageDataPresentation(
    string FileName,
    IReadOnlyList<ImageDataField> Fields,
    string ClipboardText);
