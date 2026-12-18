namespace Hexfront.Core;

/// <summary>
/// Converts between hex coordinates and flat world coordinates (x, z) for a pointy-top layout.
/// The 3D client uses this; the rules never need it.
/// </summary>
public static class HexLayout
{
    private static readonly double Sqrt3 = Math.Sqrt(3.0);

    public static (double X, double Z) ToWorld(HexCoord h, double size = 1.0) =>
        (size * (Sqrt3 * h.Q + Sqrt3 / 2.0 * h.R), size * 1.5 * h.R);

    public static HexCoord FromWorld(double x, double z, double size = 1.0)
    {
        double q = (Sqrt3 / 3.0 * x - 1.0 / 3.0 * z) / size;
        double r = (2.0 / 3.0 * z) / size;
        return Round(q, r);
    }

    /// <summary>Position of corner <paramref name="i"/> (0-5) relative to the hex center.</summary>
    public static (double X, double Z) Corner(int i, double size = 1.0)
    {
        double angle = Math.PI / 180.0 * (60.0 * i - 30.0);
        return (size * Math.Cos(angle), size * Math.Sin(angle));
    }

    private static HexCoord Round(double q, double r)
    {
        double s = -q - r;
        double rq = Math.Floor(q + 0.5);
        double rr = Math.Floor(r + 0.5);
        double rs = Math.Floor(s + 0.5);
        double dq = Math.Abs(rq - q);
        double dr = Math.Abs(rr - r);
        double ds = Math.Abs(rs - s);
        if (dq > dr && dq > ds) rq = -rr - rs;
        else if (dr > ds) rr = -rq - rs;
        return new HexCoord((int)rq, (int)rr);
    }
}
