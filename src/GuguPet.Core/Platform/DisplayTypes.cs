namespace GuguPet;

public enum DisplayEdge
{
    Left,
    Right,
    Top,
    Bottom
}

public readonly record struct WorkAreaRect(double Left, double Top, double Right, double Bottom)
{
    public double Width => Math.Max(0, Right - Left);
    public double Height => Math.Max(0, Bottom - Top);
}

public readonly record struct ForegroundWindowRect(
    IntPtr Handle,
    double Left,
    double Top,
    double Right,
    double Bottom)
{
    public double Width => Math.Max(0, Right - Left);
    public double Height => Math.Max(0, Bottom - Top);
}
