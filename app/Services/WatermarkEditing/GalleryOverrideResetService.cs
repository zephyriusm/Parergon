using Parergon.App.Models.Templates;
using Parergon.App.Models.Templates.Capabilities;
using Parergon.App.Models.WatermarkEditing;
using Parergon.App.Services.Templates;
using Parergon.App.Services.Templates.Capabilities;

namespace Parergon.App.Services.WatermarkEditing;

/// <summary>
/// Restores one property to its captured published payload while the current
/// template format still represents user designs with saved overrides.
/// The caller authorizes the property against the captured capabilities first.
/// </summary>
public static class GalleryOverrideResetService {
    public static PropertyEditResult? TryReset(
        GalleryWatermarkInstance instance,
        RuntimeTemplateOverrides current,
        PropertyEditCommand command,
        EffectiveTemplateBuilder builder,
        long currentRevision) {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(builder);
        if (command.Value is not (SliderDefaultValue or ColorDefaultValue)) {
            return null;
        }

        try {
            var definition = instance.Snapshot.Definition;
            var saved = instance.Snapshot.SavedOverrides;
            var candidate = RuntimeTemplateOverridesCloner.Clone(current);
            var infoBarId = command.Target?.InfoBarId
                ?? instance.Snapshot.Capabilities.FirstOrDefault(capability =>
                    capability.PropertyKey == command.PropertyKey)?.Target?.InfoBarId;
            if (command.PropertyKey is LogoSizeKey) {
                infoBarId ??= LogoSizeCapability.Resolve(definition)?.Target?.InfoBarId;
                if (string.IsNullOrWhiteSpace(infoBarId)) {
                    throw new ArgumentException("Logo size reset requires an information bar target.");
                }
                RestoreLogoScale(candidate, saved, infoBarId);
            }
            else if (command.PropertyKey is TextColorKey) {
                RestoreTextColor(candidate, saved, command.Target);
            }
            else if (command.PropertyKey is InfoBarSizeKey && string.IsNullOrWhiteSpace(infoBarId)) {
                throw new ArgumentException("InfoBar size reset requires an information bar target.");
            }

            var isInfoBar = command.PropertyKey is InfoBarSizeKey;
            var isSidebar = command.PropertyKey is SidebarWidthKey;
            var frame = isInfoBar || isSidebar
                ? RestoreFramePercent(definition, candidate.Frame, saved.Frame, isSidebar, infoBarId)
                : candidate.Frame;
            var restored = new RuntimeTemplateOverrides {
                LogoSizePercent = command.PropertyKey is LogoSizeKey ? saved.LogoSizePercent : candidate.LogoSizePercent,
                PhotoCorners = candidate.PhotoCorners,
                OverlayPosition = candidate.OverlayPosition,
                InfoBarPosition = candidate.InfoBarPosition,
                InfoBarSize = isInfoBar && (candidate.InfoBarSize is null || candidate.InfoBarSize.InfoBarId == infoBarId)
                    ? saved.InfoBarSize?.InfoBarId == infoBarId ? saved.InfoBarSize : null
                    : candidate.InfoBarSize,
                SidebarWidth = isSidebar ? saved.SidebarWidth : candidate.SidebarWidth,
                BackgroundModeOverride = candidate.BackgroundModeOverride,
                BackgroundBlurOverride = command.PropertyKey is BackgroundBlurKey
                    ? saved.BackgroundBlurOverride : candidate.BackgroundBlurOverride,
                BackgroundShadowOverride = command.PropertyKey is BackgroundShadowKey
                    ? saved.BackgroundShadowOverride : candidate.BackgroundShadowOverride,
                Frame = frame,
                InfoBars = candidate.InfoBars,
                Logos = candidate.Logos,
            };
            if (RuntimeTemplateOverridesComparer.AreEqual(current, restored)) {
                return PropertyEditResult.NoChange(command.PropertyKey);
            }

            var effective = builder.Build(definition, restored, instance.Snapshot.DefaultsSnapshot);
            var impact = isInfoBar || isSidebar || command.PropertyKey is LogoSizeKey
                ? PreviewImpact.Composition | PreviewImpact.CanvasGeometry
                : PreviewImpact.Composition;
            return PropertyEditResult.Committed(
                command.PropertyKey, restored, effective, checked(currentRevision + 1), impact);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException
            or NotSupportedException or OverflowException) {
            return PropertyEditResult.ValidationFailed(command.PropertyKey, exception.Message);
        }
    }

    private static FrameRuntimeOverrides? RestoreFramePercent(
        WatermarkTemplate definition,
        FrameRuntimeOverrides? current,
        FrameRuntimeOverrides? saved,
        bool isSidebar,
        string? infoBarId) {
        var frame = new FrameRuntimeOverrides {
            Top = RestoreSide(CanvasSide.Top),
            Right = RestoreSide(CanvasSide.Right),
            Bottom = RestoreSide(CanvasSide.Bottom),
            Left = RestoreSide(CanvasSide.Left),
        };
        return frame.Top is null && frame.Right is null && frame.Bottom is null && frame.Left is null
            ? null : frame;

        FrameSideRuntimeOverride? RestoreSide(CanvasSide side) {
            var patch = current?.GetSide(side);
            var templateSide = definition.Frame.GetSide(side);
            var matches = isSidebar
                ? templateSide.Type == FrameSideType.Border
                : templateSide.Type == FrameSideType.InfoBar && templateSide.InfoBarId == infoBarId;
            if (!matches) {
                return patch;
            }
            var percent = saved?.GetSide(side)?.Percent;
            return percent is null && patch?.Color is null
                ? null : new FrameSideRuntimeOverride { Percent = percent, Color = patch?.Color };
        }
    }

    private static void RestoreLogoScale(
        RuntimeTemplateOverrides candidate,
        RuntimeTemplateOverrides saved,
        string infoBarId) {
        var bar = candidate.InfoBars.SingleOrDefault(value => value.InfoBarId == infoBarId);
        var percent = saved.InfoBars.SingleOrDefault(value => value.InfoBarId == infoBarId)?.LogoScalePercent;
        if (bar is null && percent is not null) {
            bar = new InfoBarRuntimeOverride { InfoBarId = infoBarId };
            candidate.InfoBars.Add(bar);
        }
        if (bar is not null) {
            bar.LogoScalePercent = percent;
            RemoveEmptyBar(candidate, bar);
        }
    }

    private static void RestoreTextColor(
        RuntimeTemplateOverrides candidate,
        RuntimeTemplateOverrides saved,
        WatermarkPropertyTarget? target) {
        if (target is null || string.IsNullOrWhiteSpace(target.InfoBarId)
            || (target.IsCombinationLeaf
                ? string.IsNullOrWhiteSpace(target.CombinationItemId) || string.IsNullOrWhiteSpace(target.LeafId)
                : string.IsNullOrWhiteSpace(target.ItemId))) {
            throw new ArgumentException("Text color reset requires a complete text target.");
        }
        var bar = candidate.InfoBars.SingleOrDefault(value => value.InfoBarId == target.InfoBarId);
        var savedBar = saved.InfoBars.SingleOrDefault(value => value.InfoBarId == target.InfoBarId);
        if (bar is null) {
            bar = new InfoBarRuntimeOverride { InfoBarId = target.InfoBarId };
            candidate.InfoBars.Add(bar);
        }
        if (target.IsCombinationLeaf) {
            var leaf = bar.Leaves.SingleOrDefault(MatchesLeaf);
            var color = savedBar?.Leaves.SingleOrDefault(MatchesLeaf)?.Color;
            var restored = new InfoBarLeafRuntimeOverride {
                CombinationItemId = target.CombinationItemId!,
                LeafId = target.LeafId!,
                FontId = leaf?.FontId,
                Italic = leaf?.Italic,
                Bold = leaf?.Bold,
                FontSizePt = leaf?.FontSizePt,
                Color = color,
                ContentOverride = leaf?.ContentOverride,
                ContentMode = leaf?.ContentMode,
                SeparatorOverride = leaf?.SeparatorOverride,
            };
            if (leaf is not null) {
                bar.Leaves.Remove(leaf);
            }
            if (RuntimeTemplateOverridePayload.HasLeaf(restored)) {
                bar.Leaves.Add(restored);
            }
        }
        else {
            var item = bar.Items.SingleOrDefault(value => value.ItemId == target.ItemId);
            var color = savedBar?.Items.SingleOrDefault(value => value.ItemId == target.ItemId)?.Color;
            var restored = new InfoBarItemRuntimeOverride {
                ItemId = target.ItemId!,
                Active = item?.Active,
                FontId = item?.FontId,
                Italic = item?.Italic,
                Bold = item?.Bold,
                FontSizePt = item?.FontSizePt,
                Color = color,
                LogoHeightLogical = item?.LogoHeightLogical,
                AssetId = item?.AssetId,
                ConnectorText = item?.ConnectorText,
                ContentOverride = item?.ContentOverride,
                ContentMode = item?.ContentMode,
                SeparatorOverride = item?.SeparatorOverride,
            };
            if (item is not null) {
                bar.Items.Remove(item);
            }
            if (RuntimeTemplateOverridePayload.HasItem(restored)) {
                bar.Items.Add(restored);
            }
        }
        RemoveEmptyBar(candidate, bar);

        bool MatchesLeaf(InfoBarLeafRuntimeOverride leaf) =>
            leaf.CombinationItemId == target.CombinationItemId && leaf.LeafId == target.LeafId;
    }

    private static void RemoveEmptyBar(RuntimeTemplateOverrides candidate, InfoBarRuntimeOverride bar) {
        if (!RuntimeTemplateOverridePayload.HasInfoBar(bar)) {
            candidate.InfoBars.Remove(bar);
        }
    }
}
