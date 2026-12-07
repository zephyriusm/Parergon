using System.Globalization;
using Parergon.App.Models.Rendering.Containers;
using Parergon.App.Models.Templates.Documents;

namespace Parergon.App.Services.Rendering;

/// <summary>
/// Studio 的 Logo 尺寸输入规范、自动档位计算以及视觉面积软压缩策略。
/// </summary>
public static class LogoSizePolicy
{
    public const double Minimum                      = 16;
    public const double Maximum                      = 240;
    public const string AutoToken                    = "auto";
    public const double AutoReferenceWidthRatio      = 0.055;
    public const double AutoDesiredMinHeight         = 28;
    public const double AutoDesiredMaxHeight         = 72;
    public const double AutoMaxHeightOccupancy       = 0.75;
    public const double OpticalBalanceExponent       = 0.30;
    public const double MaxSoftCompressedWidthFactor = 4.5;
    public const double WordmarkMaxSoftCompressedWidthFactor = 6.5;

    public static IReadOnlyList<int> Presets
    {
        get;
    } = Array.AsReadOnly(
        [24, 32, 36, 40, 48, 56, 64, 72, 80, 96, 120, 144, 160]);

    public static bool IsAutomatic(NodeSize? size) =>
        size is null || (size.Width is ContentAxisSize && size.Height is ContentAxisSize);

    public static bool IsSingleHeightSize(NodeSize? size, out double height)
    {
        if (size is
            {
                Width: ContentAxisSize { Min: AbsoluteLength { Value: 0 }, Max: null },
                Height: FixedAxisSize { Value: AbsoluteLength length, Min: AbsoluteLength { Value: 0 }, Max: null },
            })
        {
            height = length.Value;
            return true;
        }

        height = 0;
        return false;
    }

    public static string Display(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    public static string ReadDisplaySize(NodeSize? size)
    {
        if (IsAutomatic(size))
        {
            return AutoToken;
        }

        if (size!.Height is FixedAxisSize { Value: AbsoluteLength height })
        {
            return Display(height.Value);
        }

        if (size.Width is FixedAxisSize { Value: AbsoluteLength width })
        {
            return Display(width.Value);
        }

        return AutoToken;
    }

    public static NodeSize? CreateNodeSize(string normalized)
    {
        if (string.Equals(normalized, AutoToken, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var value = double.Parse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture);
        return new NodeSize
        {
            Width = new ContentAxisSize(), Height = new FixedAxisSize { Value = new AbsoluteLength(value) },
        };
    }

    public static bool TryNormalize(string? text, out string normalized, string? autoLabel = null)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (string.Equals(trimmed, AutoToken, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "自动", StringComparison.Ordinal)
            || (!string.IsNullOrWhiteSpace(autoLabel) &&
                string.Equals(trimmed, autoLabel.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            normalized = AutoToken;
            return true;
        }

        // 先按 decimal 解析，确保十进制半数按书面直觉四舍五入。
        if (decimal.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            var rounded = decimal.Round(Math.Clamp(number, (decimal)Minimum, (decimal)Maximum), 0,
                MidpointRounding.AwayFromZero);
            normalized = rounded.ToString("0", CultureInfo.InvariantCulture);
            return true;
        }

        if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value))
        {
            return false;
        }

        var clamped = Math.Clamp(value, Minimum, Maximum);
        normalized = ((int)Math.Round(clamped, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>
    /// 按单阶段自动策略计算目标高度：优先参考已知容器内容宽度，未明确时退回照片宽度，再应用明确高度边界约束。
    /// </summary>
    public static double ResolveAutoHeight(double photoWidthDu, double? knownWidthDu, double? availableHeightDu)
    {
        var referenceWidth = knownWidthDu is > 0 ? knownWidthDu.Value : photoWidthDu;
        var baseHeight = Math.Clamp(referenceWidth * AutoReferenceWidthRatio, AutoDesiredMinHeight,
            AutoDesiredMaxHeight);
        if (availableHeightDu is { } heightLimit)
        {
            return Math.Max(0, Math.Min(baseHeight, heightLimit * AutoMaxHeightOccupancy));
        }

        return baseHeight;
    }

    /// <summary>
    /// 根据目标高度与真实宽高比计算视觉面积平衡尺寸，并按最大宽比及可用宽度上界封顶。
    /// </summary>
    public static DuSize ResolveOpticallyBalancedSize(double targetHeightDu, double aspectRatio,
        double? availableWidthDu = null, double maxWidthFactor = MaxSoftCompressedWidthFactor)
    {
        if (targetHeightDu <= 0 || !double.IsFinite(aspectRatio) || aspectRatio <= 0 || availableWidthDu is <= 0)
        {
            return DuSize.Zero;
        }

        double opticalHeight;
        double opticalWidth;
        if (aspectRatio > 1)
        {
            opticalHeight = targetHeightDu / Math.Pow(aspectRatio, OpticalBalanceExponent);
            opticalWidth  = opticalHeight * aspectRatio;
        }
        else
        {
            opticalHeight = targetHeightDu;
            opticalWidth  = targetHeightDu * aspectRatio;
        }

        var widthCap = targetHeightDu * maxWidthFactor;
        if (availableWidthDu is { } widthLimit)
        {
            widthCap = Math.Min(widthCap, widthLimit);
        }

        if (opticalWidth > widthCap)
        {
            return new DuSize(widthCap, widthCap / aspectRatio);
        }

        return new DuSize(opticalWidth, opticalHeight);
    }
}
