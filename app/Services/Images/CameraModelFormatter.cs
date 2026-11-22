using System.Text.RegularExpressions;

namespace Parergon.App.Services.Images;

/// <summary>Camera model display symbols without changing the source metadata.</summary>
public static partial class CameraModelFormatter
{
    public static string? Format(string? cameraMake, string? cameraModel)
    {
        if (string.IsNullOrWhiteSpace(cameraModel))
        {
            return null;
        }

        var make = CameraMakeFormatter.Format(cameraMake);
        if (string.Equals(make, "Nikon", StringComparison.Ordinal)
            && TryFormatNikonZ(cameraModel, out var formattedModel))
        {
            return formattedModel;
        }

        return cameraModel;
    }

    private static bool TryFormatNikonZ(string cameraModel, out string formattedModel)
    {
        formattedModel = cameraModel;
        var match = NikonZModelRegex().Match(cameraModel);
        if (!match.Success)
        {
            return false;
        }

        string body;
        if (match.Groups["number"].Success)
        {
            if (!TryFormatGeneration(match.Groups["generation"].Value, out var generation))
            {
                return false;
            }

            body = match.Groups["number"].Value + generation + match.Groups["suffix"].Value;
        }
        else
        {
            body = match.Groups["retroSuffix"].Success ? "ƒc" : "ƒ";
        }

        formattedModel = $"{match.Groups["prefix"].Value}ℤ {body}";
        return true;
    }

    private static bool TryFormatGeneration(string generation, out string formattedGeneration)
    {
        formattedGeneration = string.Empty;
        switch (generation)
        {
            case "":
                return true;
            case "2":
                formattedGeneration = "Ⅱ";
                return true;
            default:
                return false;
        }
    }

    [GeneratedRegex(
        @"\A(?<prefix>NIKON\s+)?Z\s*(?:(?<number>[0-9]+)(?:_(?<generation>[0-9]+))?(?<suffix>[A-Za-z]*)|(?<retro>f)(?<retroSuffix>c)?)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex NikonZModelRegex();
}
