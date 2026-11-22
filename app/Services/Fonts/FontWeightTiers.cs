using Parergon.App.Models.Fonts;

namespace Parergon.App.Services.Fonts;

/// <summary>The four weights a text can ask for. A font family needs only Regular; the others are optional.</summary>
public enum FontWeightTier
{
    Light,
    Regular,
    Semibold,
    Bold
}

/// <summary>The face a text is drawn with, and the styling the renderer adds because the family has no such face.</summary>
public sealed record FontFaceChoice(FontResource Face, bool SyntheticBold, bool SyntheticItalic)
{
    /// <summary>The weight the reader sees: the face's own tier, or Bold when bold is synthesized.</summary>
    public FontWeightTier Tier => SyntheticBold ? FontWeightTier.Bold : FontWeightTiers.Of(Face.Weight);
}

/// <summary>A weight a family can show, and whether it is drawn by thickening the regular face.</summary>
public sealed record FontWeightOption(FontWeightTier Tier, bool Synthetic);

/// <summary>
/// Maps numeric weights to the four tiers and picks a family's face for a requested tier. A request the
/// family cannot meet never fails: a missing heavy face falls back to the other heavy face and then to a
/// thickened regular face, a missing light face falls back to regular, and a missing italic is slanted.
/// </summary>
public static class FontWeightTiers
{
    public static IReadOnlyList<FontWeightTier> All
    {
        get;
    } =
        [FontWeightTier.Light, FontWeightTier.Regular, FontWeightTier.Semibold, FontWeightTier.Bold];

    public static FontWeightTier Of(int weight) =>
        weight < 350 ? FontWeightTier.Light
        : weight < 550 ? FontWeightTier.Regular
        : weight < 650 ? FontWeightTier.Semibold : FontWeightTier.Bold;

    /// <summary>The number a tier is stored as.</summary>
    public static int Weight(FontWeightTier tier) => tier switch
    {
        FontWeightTier.Light => 300,
        FontWeightTier.Regular => 400,
        FontWeightTier.Semibold => 600,
        _ => 700,
    };

    /// <summary>The nearest tier's number, so that any weight from 1 to 1000 becomes one of four values.</summary>
    public static int Snap(int weight) => Weight(Of(weight));

    /// <summary>The name written in template files and font manifests.</summary>
    public static string Name(FontWeightTier tier) => tier switch
    {
        FontWeightTier.Light => "light",
        FontWeightTier.Regular => "regular",
        FontWeightTier.Semibold => "semibold",
        _ => "bold",
    };

    public static bool TryParse(string? name, out FontWeightTier tier)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(Name(candidate), name, StringComparison.Ordinal))
            {
                tier = candidate;
                return true;
            }
        }

        tier = FontWeightTier.Regular;
        return false;
    }

    /// <summary>The registered faces of one family that can be opened.</summary>
    public static IEnumerable<FontResource> Family(IEnumerable<FontResource> fonts, string familyId)
    {
        var prefix = "font." + familyId + ".";
        return fonts.Where(font => font.IsAvailable && font.Id.StartsWith(prefix, StringComparison.Ordinal));
    }

    /// <summary>The face for a weight and slant, or null when the family has no face at all.</summary>
    public static FontFaceChoice? Choose(IEnumerable<FontResource> family, int weight, bool italic)
    {
        var faces = family.ToArray();
        if (faces.Length == 0)
        {
            return null;
        }

        var tier = Of(weight);

        FontResource? Pick(FontWeightTier wanted)
        {
            FontResource? Slanted(bool slant) => faces
                .Where(face => Of(face.Weight) == wanted && FontStyleSelector.IsItalic(face) == slant)
                .OrderBy(face => Math.Abs(face.Weight - Weight(wanted))).ThenBy(face => face.Id, StringComparer.Ordinal)
                .FirstOrDefault();

            return Slanted(italic) ?? (italic ? Slanted(false) : null);
        }

        FontFaceChoice Use(FontResource face, bool bold) =>
            new(face, bold, italic && !FontStyleSelector.IsItalic(face));

        FontWeightTier[] order = tier switch
        {
            FontWeightTier.Light => [FontWeightTier.Light, FontWeightTier.Regular],
            FontWeightTier.Semibold => [FontWeightTier.Semibold, FontWeightTier.Bold],
            FontWeightTier.Bold => [FontWeightTier.Bold, FontWeightTier.Semibold],
            _ => [FontWeightTier.Regular],
        };
        foreach (var wanted in order)
        {
            if (Pick(wanted) is { } face)
            {
                return Use(face, false);
            }
        }

        var heavy = tier is FontWeightTier.Semibold or FontWeightTier.Bold;
        if (heavy && Pick(FontWeightTier.Regular) is { } regular)
        {
            return Use(regular, true);
        }

        // The family has no regular face: take whatever is nearest and never thin or unslant it.
        var nearest = faces.OrderBy(face => FontStyleSelector.IsItalic(face) != italic)
            .ThenBy(face => Math.Abs(face.Weight - Weight(tier))).ThenBy(face => face.Id, StringComparer.Ordinal)
            .First();
        return Use(nearest, heavy && Of(nearest.Weight) < FontWeightTier.Semibold);
    }

    /// <summary>
    /// The weights to offer for a family: each tier it has a face for, and a synthesized Bold when it has
    /// no heavy face.
    /// </summary>
    public static IReadOnlyList<FontWeightOption> Options(IEnumerable<FontResource> family)
    {
        var real = family.Select(face => Of(face.Weight)).ToHashSet();
        if (real.Count == 0)
        {
            return [];
        }

        var options = All.Where(real.Contains).Select(tier => new FontWeightOption(tier, false)).ToList();
        if (!real.Contains(FontWeightTier.Semibold) && !real.Contains(FontWeightTier.Bold))
        {
            options.Add(new FontWeightOption(FontWeightTier.Bold, true));
        }

        return options;
    }
}
