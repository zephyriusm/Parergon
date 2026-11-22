namespace Parergon.App.Models.Images;

/// <summary>
/// The raw bytes and descriptive fields of an ICC profile embedded in an image.
/// </summary>
public sealed class EmbeddedIccProfile
{
    private readonly byte[] _data;

    public EmbeddedIccProfile(
        ReadOnlySpan<byte> data,
        string? description,
        string? colorSpace)
    {
        if (data.IsEmpty)
        {
            throw new ArgumentException("An ICC profile cannot be empty.", nameof(data));
        }

        _data       = data.ToArray();
        Description = description;
        ColorSpace  = colorSpace;
    }

    private EmbeddedIccProfile(
        byte[] ownedData,
        string? description,
        string? colorSpace)
    {
        _data       = ownedData;
        Description = description;
        ColorSpace  = colorSpace;
    }

    /// <summary>
    /// Takes exclusive ownership of a non-pooled array without copying it.
    /// The caller must not retain or mutate the array after this call.
    /// </summary>
    internal static EmbeddedIccProfile FromOwnedBytes(
        byte[] data,
        string? description,
        string? colorSpace)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length == 0)
        {
            throw new ArgumentException("An ICC profile cannot be empty.", nameof(data));
        }

        return new EmbeddedIccProfile(data, description, colorSpace);
    }

    public int ByteLength => _data.Length;

    public string? Description
    {
        get;
    }

    public string? ColorSpace
    {
        get;
    }

    public ReadOnlyMemory<byte> Data => _data;
}
