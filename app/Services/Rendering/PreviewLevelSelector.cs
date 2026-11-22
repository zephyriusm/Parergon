using Parergon.App.Models.Rendering;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Selects the smallest sufficient proxy tier while using asymmetric
/// hysteresis to avoid quality churn near level boundaries.
/// </summary>
public sealed class PreviewLevelSelector
{
    private readonly PreviewQualitySettings           _settings;
    private readonly IReadOnlyList<PreviewProxyLevel> _orderedLevels;

    public PreviewLevelSelector(PreviewQualitySettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        if (!double.IsFinite(_settings.UpgradeHysteresisFactor) || _settings.UpgradeHysteresisFactor < 1d
                                                                || !double.IsFinite(_settings
                                                                    .DowngradeHysteresisFactor) ||
                                                                _settings.DowngradeHysteresisFactor <= 0d
                                                                || _settings.DowngradeHysteresisFactor >= 1d
                                                                || _settings.DowngradeDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), "Preview hysteresis settings are invalid.");
        }

        _orderedLevels = _settings.Levels
            .Distinct()
            .OrderBy(static level => level == PreviewProxyLevel.Original ? int.MaxValue : (int)level)
            .ToArray();
        if (_orderedLevels.Count == 0 || _orderedLevels[^1] != PreviewProxyLevel.Original)
        {
            throw new ArgumentException("Preview quality levels must end with Original.", nameof(settings));
        }
    }

    public PreviewProxyLevel Select(
        PreviewResolutionRequirement requirement,
        int orientedOriginalLongEdge,
        PreviewProxyLevel? currentLevel)
    {
        if (!requirement.IsValid || orientedOriginalLongEdge <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(requirement), "Preview resolution requirement is invalid.");
        }

        var idealLevel = SelectIdeal(requirement.RequiredSourceLongEdge, orientedOriginalLongEdge);
        if (currentLevel is null)
        {
            return idealLevel;
        }

        var currentTarget = GetTargetLongEdge(currentLevel.Value, orientedOriginalLongEdge);
        var idealTarget   = GetTargetLongEdge(idealLevel, orientedOriginalLongEdge);
        if (idealTarget > currentTarget)
        {
            return requirement.RequiredSourceLongEdge > currentTarget * _settings.UpgradeHysteresisFactor
                ? idealLevel
                : currentLevel.Value;
        }

        if (idealTarget < currentTarget)
        {
            return requirement.RequiredSourceLongEdge <= idealTarget * _settings.DowngradeHysteresisFactor
                ? idealLevel
                : currentLevel.Value;
        }

        return currentLevel.Value;
    }

    public int GetTargetLongEdge(PreviewProxyLevel level, int orientedOriginalLongEdge)
    {
        if (orientedOriginalLongEdge <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(orientedOriginalLongEdge));
        }

        return level == PreviewProxyLevel.Original
            ? orientedOriginalLongEdge
            : Math.Min((int)level, orientedOriginalLongEdge);
    }

    private PreviewProxyLevel SelectIdeal(int requiredLongEdge, int orientedOriginalLongEdge)
    {
        foreach (var level in _orderedLevels)
        {
            if (level == PreviewProxyLevel.Original)
            {
                return PreviewProxyLevel.Original;
            }

            var target = Math.Min((int)level, orientedOriginalLongEdge);
            if (target >= requiredLongEdge)
            {
                return target == orientedOriginalLongEdge
                    ? PreviewProxyLevel.Original
                    : level;
            }
        }

        return PreviewProxyLevel.Original;
    }
}
