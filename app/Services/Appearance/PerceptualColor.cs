using Parergon.App.Models.Templates;

namespace Parergon.App.Services.Appearance;

/// <summary>基于 OKLCH 感知色彩空间和 APCA-W3 对比度的无 UI 依赖色彩引擎。</summary>
public readonly record struct OklchColor(double L, double C, double H);

/// <summary>为水印自动对比色渲染及未来深浅/自定义主题派生提供共享感知对比度与色阶求解能力。</summary>
public static class PerceptualColor
{
    public static readonly ArgbColor DefaultDarkForeground  = new(255, 24, 24, 27);   // #FF18181B 曜石炭黑
    public static readonly ArgbColor DefaultLightForeground = new(255, 248, 250, 252); // #FFF8FAFC 微冷柔白

    /// <summary>从 8 位 sRGB 通道转换至 OKLCH 色彩空间（H 单位为度 [0, 360)）。</summary>
    public static OklchColor FromSrgb(byte r, byte g, byte b)
    {
        var lr = SrgbToLinear(r / 255d);
        var lg = SrgbToLinear(g / 255d);
        var lb = SrgbToLinear(b / 255d);

        var l = 0.4122214708 * lr + 0.5363325363 * lg + 0.0514459929 * lb;
        var m = 0.2119034982 * lr + 0.6806995451 * lg + 0.1073969566 * lb;
        var s = 0.0883024619 * lr + 0.2817188376 * lg + 0.6299787005 * lb;

        var l_ = Math.Cbrt(l);
        var m_ = Math.Cbrt(m);
        var s_ = Math.Cbrt(s);

        var L = 0.2104542553 * l_ + 0.7936177850 * m_ - 0.0040720468 * s_;
        var a = 1.9779984951 * l_ - 2.4285922050 * m_ + 0.4505937099 * s_;
        var bLab = 0.0259040371 * l_ + 0.7827717662 * m_ - 0.8086757660 * s_;

        var C = Math.Sqrt(a * a + bLab * bLab);
        var H = C < 1e-7 ? 0d : Math.Atan2(bLab, a) * (180d / Math.PI);
        if (H < 0)
        {
            H += 360d;
        }

        return new OklchColor(L, C, H);
    }

    public static OklchColor FromArgb(ArgbColor color) => FromSrgb(color.Red, color.Green, color.Blue);

    /// <summary>将 OKLCH 转换回 sRGB ArgbColor；超出 sRGB 色域时固定 L 与 H 二分收缩彩度 C。</summary>
    public static ArgbColor ToArgb(OklchColor oklch, byte alpha = 255)
    {
        var L = Math.Clamp(oklch.L, 0d, 1d);
        var C = Math.Max(0d, oklch.C);
        var rad = oklch.H * (Math.PI / 180d);
        var cosH = Math.Cos(rad);
        var sinH = Math.Sin(rad);

        var (lr, lg, lb) = OklabToLinearSrgb(L, C * cosH, C * sinH);
        if (!InGamut(lr, lg, lb) && C > 0d)
        {
            var lo = 0d;
            var hi = C;
            for (var i = 0; i < 24; i++)
            {
                var mid = (lo + hi) * 0.5d;
                var candidate = OklabToLinearSrgb(L, mid * cosH, mid * sinH);
                if (InGamut(candidate.R, candidate.G, candidate.B))
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            (lr, lg, lb) = OklabToLinearSrgb(L, lo * cosH, lo * sinH);
        }

        return new ArgbColor(
            alpha,
            ToByte(LinearToSrgb(Math.Clamp(lr, 0d, 1d))),
            ToByte(LinearToSrgb(Math.Clamp(lg, 0d, 1d))),
            ToByte(LinearToSrgb(Math.Clamp(lb, 0d, 1d))));
    }

    /// <summary>计算 APCA-W3 0.0.98G-4g 感知亮度 Y（含暗部软钳位）。</summary>
    public static double ComputeApcaLuminance(double srgbR, double srgbG, double srgbB)
    {
        var r = Math.Clamp(srgbR, 0d, 1d);
        var g = Math.Clamp(srgbG, 0d, 1d);
        var b = Math.Clamp(srgbB, 0d, 1d);
        var y = 0.2126729 * Math.Pow(r, 2.4) + 0.7151522 * Math.Pow(g, 2.4) + 0.0721750 * Math.Pow(b, 2.4);
        return y < 0.022 ? y + Math.Pow(0.022 - y, 1.414) : y;
    }

    public static double ComputeApcaLuminance(byte r, byte g, byte b) =>
        ComputeApcaLuminance(r / 255d, g / 255d, b / 255d);

    public static double ComputeApcaLuminance(ArgbColor color) =>
        ComputeApcaLuminance(color.Red, color.Green, color.Blue);

    /// <summary>计算 APCA Lc 值（亮底深字返回正值，暗底浅字返回负值）。</summary>
    public static double ComputeApcaLc(double textY, double bgY)
    {
        if (Math.Abs(bgY - textY) < 0.0005)
        {
            return 0d;
        }

        if (bgY > textY)
        {
            var sapc = (Math.Pow(bgY, 0.56) - Math.Pow(textY, 0.57)) * 1.14;
            return sapc < 0.1 ? 0d : (sapc - 0.027) * 100d;
        }
        else
        {
            var sapc = (Math.Pow(bgY, 0.65) - Math.Pow(textY, 0.62)) * 1.14;
            return sapc > -0.1 ? 0d : (sapc + 0.027) * 100d;
        }
    }

    public static double ComputeApcaLc(ArgbColor foreground, ArgbColor background) =>
        ComputeApcaLc(ComputeApcaLuminance(foreground), ComputeApcaLuminance(background));

    /// <summary>根据 APCA 绝对对比度在深/浅前景色候选中择优返回更清晰的一方。</summary>
    public static ArgbColor SelectReadableForeground(ArgbColor background, ArgbColor? dark = null, ArgbColor? light = null)
    {
        var darkCandidate  = dark ?? DefaultDarkForeground;
        var lightCandidate = light ?? DefaultLightForeground;
        var bgY            = ComputeApcaLuminance(background);
        var darkLc         = Math.Abs(ComputeApcaLc(ComputeApcaLuminance(darkCandidate), bgY));
        var lightLc        = Math.Abs(ComputeApcaLc(ComputeApcaLuminance(lightCandidate), bgY));
        return darkLc >= lightLc ? darkCandidate : lightCandidate;
    }

    /// <summary>基于背景亮度反方向偏移 deltaLightness 并限制彩度，生成清晰可辨的柔和选中底色。</summary>
    public static ArgbColor DeriveSoftSurface(ArgbColor accentSeed, ArgbColor background,
        double deltaLightness = 0.085, double maxChroma = 0.045)
    {
        var bgLch   = FromArgb(background);
        var seedLch = FromArgb(accentSeed);
        var targetL = bgLch.L > 0.5
            ? bgLch.L - Math.Abs(deltaLightness)
            : bgLch.L + Math.Abs(deltaLightness);
        targetL = Math.Clamp(targetL, 0.04, 0.96);
        var targetC = Math.Min(seedLch.C, Math.Max(0d, maxChroma));
        return ToArgb(new OklchColor(targetL, targetC, seedLch.H), background.Alpha == 0 ? (byte)255 : background.Alpha);
    }

    /// <summary>固定色相与彩度，沿 OKLCH 亮度轴二分求解在给定背景上满足最小 |Lc| 的前景色。</summary>
    public static ArgbColor AdjustLightnessForContrast(ArgbColor seed, ArgbColor background, double targetMinAbsLc = 60.0)
    {
        var bgY = ComputeApcaLuminance(background);
        if (Math.Abs(ComputeApcaLc(ComputeApcaLuminance(seed), bgY)) >= targetMinAbsLc)
        {
            return seed;
        }

        var seedLch = FromArgb(seed);
        var bgLch   = FromArgb(background);

        bool TrySolveDirection(bool darker, out ArgbColor solved)
        {
            var limitL = darker ? 0d : 1d;
            var limitColor = ToArgb(new OklchColor(limitL, seedLch.C, seedLch.H), seed.Alpha);
            if (Math.Abs(ComputeApcaLc(ComputeApcaLuminance(limitColor), bgY)) < targetMinAbsLc)
            {
                solved = limitColor;
                return false;
            }

            // lo 靠近 seed.L（可能不达标），hi 靠近目标极值（已确认达标）
            var lo = darker ? Math.Min(seedLch.L, bgLch.L) : Math.Max(seedLch.L, bgLch.L);
            var hi = limitL;
            var best = limitColor;
            for (var i = 0; i < 24; i++)
            {
                var mid = (lo + hi) * 0.5d;
                var candidate = ToArgb(new OklchColor(mid, seedLch.C, seedLch.H), seed.Alpha);
                if (Math.Abs(ComputeApcaLc(ComputeApcaLuminance(candidate), bgY)) >= targetMinAbsLc)
                {
                    best = candidate;
                    hi = mid;
                }
                else
                {
                    lo = mid;
                }
            }

            solved = best;
            return true;
        }

        var preferDarker = bgY > 0.18;
        if (TrySolveDirection(preferDarker, out var primary))
        {
            return primary;
        }

        if (TrySolveDirection(!preferDarker, out var secondary))
        {
            return secondary;
        }

        var primaryLc   = Math.Abs(ComputeApcaLc(ComputeApcaLuminance(primary), bgY));
        var secondaryLc = Math.Abs(ComputeApcaLc(ComputeApcaLuminance(secondary), bgY));
        return primaryLc >= secondaryLc ? primary : secondary;
    }

    /// <summary>在 OKLab 感知均匀空间中按比例 t∈[0,1] 混合两色，避免灰阶或低饱和混合产生假色偏。</summary>
    public static ArgbColor BlendOklab(ArgbColor from, ArgbColor to, double t)
    {
        var clamped = Math.Clamp(t, 0d, 1d);
        var lab1    = ToOklab(from.Red, from.Green, from.Blue);
        var lab2    = ToOklab(to.Red, to.Green, to.Blue);
        var l       = lab1.L + (lab2.L - lab1.L) * clamped;
        var a       = lab1.A + (lab2.A - lab1.A) * clamped;
        var b       = lab1.B + (lab2.B - lab1.B) * clamped;
        var (lr, lg, lb) = OklabToLinearSrgb(l, a, b);
        var alpha = (byte)Math.Clamp((int)Math.Round(from.Alpha + (to.Alpha - from.Alpha) * clamped), 0, 255);
        return new ArgbColor(
            alpha,
            ToByte(LinearToSrgb(Math.Clamp(lr, 0d, 1d))),
            ToByte(LinearToSrgb(Math.Clamp(lg, 0d, 1d))),
            ToByte(LinearToSrgb(Math.Clamp(lb, 0d, 1d))));
    }

    /// <summary>在指定底色上微调实心填充强调色的明度，确保所选可读前景字满足最小 |Lc| 阈值。</summary>
    public static (ArgbColor Fill, ArgbColor Foreground) EnsureReadableSolidAccent(
        ArgbColor seed, double targetMinAbsLc = 60.0)
    {
        var fg = SelectReadableForeground(seed);
        if (Math.Abs(ComputeApcaLc(fg, seed)) >= targetMinAbsLc)
        {
            return (seed, fg);
        }

        var seedLch  = FromArgb(seed);
        var isLightFg = FromArgb(fg).L > 0.5;
        // 亮字（#F8FAFC）需要更暗的背景；暗字（#18181B）需要更亮的背景。
        var lo = seedLch.L;
        var hi = isLightFg ? 0.04d : 0.96d;
        var best = seed;
        for (var i = 0; i < 24; i++)
        {
            var mid = (lo + hi) * 0.5d;
            var candidate = ToArgb(new OklchColor(mid, seedLch.C, seedLch.H), seed.Alpha);
            if (Math.Abs(ComputeApcaLc(fg, candidate)) >= targetMinAbsLc)
            {
                best = candidate;
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }

        return (best, fg);
    }

    private static (double L, double A, double B) ToOklab(byte r, byte g, byte b)
    {
        var lr = SrgbToLinear(r / 255d);
        var lg = SrgbToLinear(g / 255d);
        var lb = SrgbToLinear(b / 255d);

        var l_ = Math.Cbrt(0.4122214708 * lr + 0.5363325363 * lg + 0.0514459929 * lb);
        var m_ = Math.Cbrt(0.2119034982 * lr + 0.6806995451 * lg + 0.1073969566 * lb);
        var s_ = Math.Cbrt(0.0883024619 * lr + 0.2817188376 * lg + 0.6299787005 * lb);

        return (
            0.2104542553 * l_ + 0.7936177850 * m_ - 0.0040720468 * s_,
            1.9779984951 * l_ - 2.4285922050 * m_ + 0.4505937099 * s_,
            0.0259040371 * l_ + 0.7827717662 * m_ - 0.8086757660 * s_);
    }

    private static (double R, double G, double B) OklabToLinearSrgb(double L, double a, double b)
    {
        var l_ = L + 0.3963377774 * a + 0.2158037573 * b;
        var m_ = L - 0.1055613458 * a - 0.0638541728 * b;
        var s_ = L - 0.0894841775 * a - 1.2914855480 * b;

        var l = l_ * l_ * l_;
        var m = m_ * m_ * m_;
        var s = s_ * s_ * s_;

        return (
            +4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
            -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
            -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
    }

    private static bool InGamut(double r, double g, double b) =>
        r >= -1e-6 && r <= 1.000001 &&
        g >= -1e-6 && g <= 1.000001 &&
        b >= -1e-6 && b <= 1.000001;

    private static double SrgbToLinear(double c) =>
        c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    private static double LinearToSrgb(double c) =>
        c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1d / 2.4) - 0.055;

    private static byte ToByte(double srgb) =>
        (byte)Math.Clamp((int)Math.Round(srgb * 255d), 0, 255);
}
