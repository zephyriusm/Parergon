using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Parergon.App.Models.Images;

namespace Parergon.App.Models.Templates;

/// <summary>A portable, oriented sRGB sample used by both built-in and saved previews.</summary>
public sealed record TemplatePreviewSampleRegistration(
    string File,
    string? Sha256,
    int Width,
    int Height,
    int LayoutWidth,
    int LayoutHeight,
    ImageMetadata Metadata);

public sealed record TemplatePreviewSample(string FilePath, TemplatePreviewSampleRegistration Registration)
{
    public const int MaximumLongEdge = 1536;

    /// <summary>Visual identity excludes the sample's installation directory and filename.</summary>
    public string Identity
    {
        get
        {
            var fingerprint = string.Join("|", "template-preview-sample-v1",
                (Registration.Sha256 ?? GetContentHash()).ToUpperInvariant(),
                Registration.LayoutWidth.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Registration.LayoutHeight.ToString(System.Globalization.CultureInfo.InvariantCulture),
                JsonSerializer.Serialize(Registration.Metadata));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)));
        }
    }

    private string GetContentHash()
    {
        using var stream = File.OpenRead(FilePath);
        return Convert.ToHexString(SHA256.HashData(stream));
    }
}
