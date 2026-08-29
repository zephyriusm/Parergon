namespace Watermark.App.Models.Images;

/// <summary>
/// The raw bytes and descriptive fields of an ICC profile embedded in an image.
/// </summary>
public sealed class EmbeddedIccProfile {
    private readonly byte[] _data;

    public EmbeddedIccProfile(
        ReadOnlySpan<byte> data,
        string? description,
        string? colorSpace) {
        if (data.IsEmpty) {
            throw new ArgumentException("An ICC profile cannot be empty.", nameof(data));
        }

        _data = data.ToArray();
        Description = description;
        ColorSpace = colorSpace;
    }

    public int ByteLength => _data.Length;

    public string? Description { get; }

    public string? ColorSpace { get; }

    public ReadOnlyMemory<byte> Data => _data;
}
