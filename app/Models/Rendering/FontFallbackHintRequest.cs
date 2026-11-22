using Parergon.App.Models.Fonts;
using Parergon.App.Models.Native;

namespace Parergon.App.Models.Rendering;

/// <summary>Already resolved font inputs, using the same faces and pixel size as the render plan.</summary>
public sealed record FontFallbackHintRequest(
    FontResource Font,
    double FontSizePixels,
    NativeFontFallbacks? Fallbacks,
    string Text,
    bool SyntheticItalic = false,
    bool SyntheticBold = false);
