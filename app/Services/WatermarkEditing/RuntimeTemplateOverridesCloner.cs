using Parergon.App.Models.Templates;

namespace Parergon.App.Services.WatermarkEditing;

/// <summary>
/// Creates isolated session-override snapshots for atomic edit candidates and
/// per-template session storage.
/// </summary>
public static class RuntimeTemplateOverridesCloner {
    public static RuntimeTemplateOverrides Clone(RuntimeTemplateOverrides? source) {
        return new RuntimeTemplateOverrides {
            LogoSizePercent = source?.LogoSizePercent,
            PhotoCorners = source?.PhotoCorners is { } photoCorners ? photoCorners with { } : null,
            OverlayPosition = source?.OverlayPosition is { } overlayPosition
                ? new OverlayPositionRuntimeOverride {
                    OverlayId = overlayPosition.OverlayId,
                    Anchor = overlayPosition.Anchor,
                }
                : null,
            InfoBarPosition = source?.InfoBarPosition is { } position
                ? new InfoBarPositionRuntimeOverride {
                    InfoBarId = position.InfoBarId,
                    Side = position.Side,
                }
                : null,
            InfoBarSize = source?.InfoBarSize is { } infoBarSize
                ? new InfoBarSizeRuntimeOverride {
                    InfoBarId = infoBarSize.InfoBarId,
                    Percent = infoBarSize.Percent,
                }
                : null,
            SidebarWidth = source?.SidebarWidth is { } sidebarWidth
                ? new SidebarWidthRuntimeOverride {
                    Percent = sidebarWidth.Percent,
                }
                : null,
            BackgroundModeOverride = source?.BackgroundModeOverride,
            BackgroundBlurOverride = source?.BackgroundBlurOverride,
            BackgroundShadowOverride = source?.BackgroundShadowOverride,
            Frame = CloneFrame(source?.Frame),
            InfoBars = CloneInfoBars(source?.InfoBars),
            Logos = CloneLogos(source?.Logos),
        };
    }

    private static List<LogoSourceRuntimeOverride> CloneLogos(
        List<LogoSourceRuntimeOverride>? source) {
        var clone = new List<LogoSourceRuntimeOverride>();
        if (source is null) {
            return clone;
        }

        foreach (var logo in source) {
            clone.Add(logo is null ? null! : new LogoSourceRuntimeOverride {
                Slot = logo.Slot,
                InfoBarId = logo.InfoBarId,
                ItemId = logo.ItemId,
                Source = logo.Source,
            });
        }

        return clone;
    }

    private static FrameRuntimeOverrides? CloneFrame(FrameRuntimeOverrides? source) {
        return source is null
            ? null
            : new FrameRuntimeOverrides {
                Top = CloneSide(source.Top),
                Right = CloneSide(source.Right),
                Bottom = CloneSide(source.Bottom),
                Left = CloneSide(source.Left),
            };
    }

    private static FrameSideRuntimeOverride? CloneSide(FrameSideRuntimeOverride? source) {
        return source is null
            ? null
            : new FrameSideRuntimeOverride {
                Percent = source.Percent,
                Color = source.Color,
            };
    }

    private static List<InfoBarRuntimeOverride> CloneInfoBars(
        List<InfoBarRuntimeOverride>? source) {
        var clone = new List<InfoBarRuntimeOverride>();
        if (source is null) {
            return clone;
        }

        foreach (var infoBar in source) {
            clone.Add(infoBar is null ? null! : new InfoBarRuntimeOverride {
                InfoBarId = infoBar.InfoBarId,
                LogoScalePercent = infoBar.LogoScalePercent,
                DefaultSeparatorOverride = CloneSeparatorOverride(infoBar.DefaultSeparatorOverride),
                Items = CloneItems(infoBar.Items),
                Leaves = CloneLeaves(infoBar.Leaves),
            });
        }

        return clone;
    }

    private static List<InfoBarItemRuntimeOverride> CloneItems(
        List<InfoBarItemRuntimeOverride>? source) {
        var clone = new List<InfoBarItemRuntimeOverride>();
        if (source is null) {
            return clone;
        }

        foreach (var item in source) {
            clone.Add(item is null ? null! : new InfoBarItemRuntimeOverride {
                ItemId = item.ItemId,
                Active = item.Active,
                FontId = item.FontId,
                Italic = item.Italic,
                Bold = item.Bold,
                FontSizePt = item.FontSizePt,
                Color = item.Color,
                LogoHeightLogical = item.LogoHeightLogical,
                AssetId = item.AssetId,
                ConnectorText = item.ConnectorText,
                ContentOverride = item.ContentOverride is null
                    ? null
                    : TextContentUtilities.Clone(item.ContentOverride),
                ContentMode = item.ContentMode,
                SeparatorOverride = CloneSeparatorOverride(item.SeparatorOverride),
            });
        }

        return clone;
    }

    private static List<InfoBarLeafRuntimeOverride> CloneLeaves(
        List<InfoBarLeafRuntimeOverride>? source) {
        var clone = new List<InfoBarLeafRuntimeOverride>();
        if (source is null) {
            return clone;
        }

        foreach (var leaf in source) {
            clone.Add(leaf is null ? null! : new InfoBarLeafRuntimeOverride {
                CombinationItemId = leaf.CombinationItemId,
                LeafId = leaf.LeafId,
                FontId = leaf.FontId,
                Italic = leaf.Italic,
                Bold = leaf.Bold,
                FontSizePt = leaf.FontSizePt,
                Color = leaf.Color,
                ContentOverride = leaf.ContentOverride is null
                    ? null
                    : TextContentUtilities.Clone(leaf.ContentOverride),
                ContentMode = leaf.ContentMode,
                SeparatorOverride = CloneSeparatorOverride(leaf.SeparatorOverride),
            });
        }

        return clone;
    }

    private static SeparatorOverride? CloneSeparatorOverride(
        SeparatorOverride? source) {
        return source is null
            ? null
            : new SeparatorOverride(source.Mode, source.Value);
    }
}
