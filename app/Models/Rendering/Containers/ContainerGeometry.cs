namespace Parergon.App.Models.Rendering.Containers;

public readonly record struct DuSize(double Width, double Height)
{
    public static DuSize Zero
    {
        get;
    } = new(0, 0);
}

public readonly record struct DuRect(double X, double Y, double Width, double Height)
{
    public double Right   => X + Width;
    public double Bottom  => Y + Height;
    public bool   HasArea => Width > 0 && Height > 0;

    public DuRect Intersect(DuRect other)
    {
        var left = Math.Max(X, other.X);
        var top  = Math.Max(Y, other.Y);
        return new DuRect(left, top, Math.Max(0, Math.Min(Right, other.Right) - left),
            Math.Max(0, Math.Min(Bottom, other.Bottom) - top));
    }

    public DuRect Inset(DuInsets inset) => new(X + Math.Min(Width, inset.Left), Y + Math.Min(Height, inset.Top),
        Math.Max(0, Width - inset.Horizontal), Math.Max(0, Height - inset.Vertical));
}

public readonly record struct DuInsets(double Left, double Top, double Right, double Bottom)
{
    public static DuInsets Zero
    {
        get;
    } = new(0, 0, 0, 0);

    public static DuInsets Uniform(double value) => new(value, value, value, value);
    public double Horizontal => Left + Right;
    public double Vertical   => Top + Bottom;
}

public readonly record struct AxisConstraint
{
    private AxisConstraint(bool isDefinite, double minimum, double maximum)
    {
        IsDefinite = isDefinite;
        Minimum    = minimum;
        Maximum    = maximum;
    }

    public bool IsDefinite
    {
        get;
    }

    public double Minimum
    {
        get;
    }

    public double Maximum
    {
        get;
    }

    public double Value => IsDefinite
        ? Minimum
        : throw new InvalidOperationException("An intrinsic axis has no definite value.");

    public static AxisConstraint Definite(double value) => new(true, value, value);

    public static AxisConstraint Intrinsic(double min = 0, double max = double.PositiveInfinity) =>
        new(false, min, max);
}

public sealed record LayoutMeasureContext(DuSize PhotoSize, AxisConstraint Width, AxisConstraint Height);

public sealed class ContainerLayoutException : ArgumentException
{
    public ContainerLayoutException(string path, string message, Exception? innerException = null)
        : base($"{path}: {message}", innerException)
    {
        Path = path;
    }

    public string Path
    {
        get;
    }
}
