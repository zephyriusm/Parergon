using Parergon.App.Models.Logos;
using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;

namespace Parergon.App.Services.Templates.Capabilities;

/// <summary>Application-owned group setting, available without a sidecar declaration.</summary>
public static class LogoSizeCapability {
    public static ResolvedCapability Create(
        InfoBar? infoBar = null,
        CapabilityMode mode = CapabilityMode.Editable) => new() {
        PropertyKey = new LogoSizeKey(),
        Mode = mode,
        Editable = mode == CapabilityMode.Editable,
        Target = new WatermarkCapabilityTarget {
            Kind = CapabilityTargetKind.InfoBar,
            InfoBarId = infoBar?.Id,
            DefaultPercent = infoBar?.LogoScalePercent ?? LogoSizeSettings.DefaultPercent,
        },
        Minimum = LogoSizeSettings.MinimumPercent,
        Maximum = LogoSizeSettings.MaximumPercent,
        Step = LogoSizeSettings.Step,
    };

    public static ResolvedCapability? Resolve(WatermarkTemplate template, string? infoBarId = null) {
        if (infoBarId is null
            && LogoSlotResolver.TryResolve(template, LogoSlot.Logo1, out var slot)) {
            infoBarId = slot?.InfoBarId;
        }
        var matches = template.InfoBars.Where(bar =>
            (infoBarId is null || string.Equals(bar.Id, infoBarId, StringComparison.Ordinal))
            && bar.Items.Any(item => item is LogoInfoBarItem)).ToArray();
        return matches.Length == 1 ? Create(matches[0]) : null;
    }
}
