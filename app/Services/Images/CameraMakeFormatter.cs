namespace Parergon.App.Services.Images;

/// <summary>Shared camera manufacturer display names for image data and templates.</summary>
public static class CameraMakeFormatter
{
    private static readonly IReadOnlyDictionary<string, string> _names =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["APPLE"]                       = "Apple",
            ["CANON"]                       = "Canon",
            ["CANON INC."]                  = "Canon",
            ["DJI"]                         = "DJI",
            ["FUJIFILM"]                    = "Fujifilm",
            ["GOOGLE"]                      = "Google",
            ["HASSELBLAD"]                  = "Hasselblad",
            ["LEICA"]                       = "Leica",
            ["LEICA CAMERA AG"]             = "Leica",
            ["NIKON"]                       = "Nikon",
            ["NIKON CORPORATION"]           = "Nikon",
            ["OLYMPUS"]                     = "Olympus",
            ["OLYMPUS IMAGING CORP."]       = "Olympus",
            ["OM DIGITAL SOLUTIONS"]        = "OM System",
            ["PANASONIC"]                   = "Panasonic",
            ["PENTAX"]                      = "Pentax",
            ["RICOH"]                       = "Ricoh",
            ["RICOH IMAGING COMPANY, LTD."] = "Ricoh",
            ["SAMSUNG"]                     = "Samsung",
            ["SONY"]                        = "Sony",
        };

    public static string? Format(string? cameraMake)
    {
        if (string.IsNullOrWhiteSpace(cameraMake))
        {
            return null;
        }

        var value = cameraMake.Trim();
        return _names.TryGetValue(value, out var name) ? name : value;
    }

    /// <summary>模板水印展示用的相机厂商名称：先按已知厂商规范化简化，再统一转为全大写。</summary>
    public static string? FormatUppercase(string? cameraMake) => Format(cameraMake)?.ToUpperInvariant();
}
