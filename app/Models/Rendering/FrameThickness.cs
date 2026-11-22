namespace Parergon.App.Models.Rendering;

/// <summary>
/// Pixel thickness for each of the four frame edges.
/// </summary>
public readonly record struct FrameThickness
{
    public FrameThickness(int top, int right, int bottom, int left)
    {
        if (top < 0 || right < 0 || bottom < 0 || left < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(top), "Frame thickness values cannot be negative.");
        }

        Top    = top;
        Right  = right;
        Bottom = bottom;
        Left   = left;
    }

    public int Top
    {
        get;
    }

    public int Right
    {
        get;
    }

    public int Bottom
    {
        get;
    }

    public int Left
    {
        get;
    }

    public int Horizontal => checked(Left + Right);

    public int Vertical => checked(Top + Bottom);
}
