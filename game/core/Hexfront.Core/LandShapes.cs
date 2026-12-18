namespace Hexfront.Core;

/// <summary>
/// Gives every tile a "how land-like is this spot" number for the chosen map type. The generator later picks a
/// sea level so that a target share of tiles end up as land, so only the ordering of these numbers matters.
/// </summary>
internal static class LandShapes
{
    private const double HexWidth = 1.7320508;

    public static double[] Build(MapSettings s)
    {
        int w = s.Width, h = s.Height;
        var field = new double[w * h];
        var blobs = s.Type == MapType.Continents ? ContinentBlobs(s) : null;

        for (int row = 0; row < h; row++)
        {
            for (int col = 0; col < w; col++)
            {
                double nx = (col + 0.5) / w;
                double ny = (row + 0.5) / h;
                double wx = (col + 0.5 * (row & 1)) * HexWidth; // world position, so noise isn't stretched
                double wz = row * 1.5;

                double v = s.Type switch
                {
                    MapType.Pangaea => Pangaea(s.Seed, nx, ny, wx, wz),
                    MapType.Continents => Continents(s.Seed, blobs!, nx, ny, wx, wz),
                    MapType.Archipelago => Archipelago(s.Seed, wx, wz),
                    MapType.InlandSea => InlandSea(s.Seed, nx, ny, wx, wz),
                    _ => throw new ArgumentOutOfRangeException(nameof(s)),
                };

                field[row * w + col] = v - BorderPenalty(col, row, w, h) - PolarPenalty(row, h);
            }
        }
        return field;
    }

    /// <summary>Share of the (non-polar) map that should be land.</summary>
    public static double TargetLand(MapType type) => type switch
    {
        MapType.Pangaea => 0.34,
        MapType.Continents => 0.34,
        MapType.Archipelago => 0.24,
        MapType.InlandSea => 0.42,
        _ => 0.33,
    };

    // ---- Shapes ------------------------------------------------------------

    private static double Pangaea(int seed, double nx, double ny, double wx, double wz)
    {
        double shape = 1.0 - Ellipse(nx, ny, 0.5, 0.5, 0.40, 0.42);
        double noise = Noise.Fbm(seed, wx * 0.06, wz * 0.06, 5) - 0.5;
        return shape * 1.1 + noise * 1.0;
    }

    private readonly record struct Blob(double Cx, double Cy, double Rx, double Ry, double Weight);

    private static List<Blob> ContinentBlobs(MapSettings s)
    {
        var blobs = new List<Blob>();
        int continents = s.PlayerCount <= 4 ? 2 : s.PlayerCount <= 6 ? 3 : 4;

        (double X, double Y, double Rx, double Ry)[] layout = continents switch
        {
            2 => new[] { (0.27, 0.50, 0.21, 0.34), (0.73, 0.50, 0.21, 0.34) },
            3 => new[] { (0.24, 0.34, 0.19, 0.24), (0.76, 0.34, 0.19, 0.24), (0.50, 0.72, 0.22, 0.22) },
            _ => new[] { (0.26, 0.30, 0.20, 0.22), (0.74, 0.30, 0.20, 0.22), (0.26, 0.72, 0.20, 0.22), (0.74, 0.72, 0.20, 0.22) },
        };

        for (int i = 0; i < layout.Length; i++)
        {
            double jx = (Noise.Hash01(i, 1, s.Seed) - 0.5) * 0.06;
            double jy = (Noise.Hash01(i, 2, s.Seed) - 0.5) * 0.06;
            blobs.Add(new Blob(layout[i].X + jx, layout[i].Y + jy, layout[i].Rx, layout[i].Ry, 1.0));
        }

        // A few small islands between the continents.
        for (int i = 0; i < 5; i++)
        {
            double cx = 0.12 + Noise.Hash01(i, 3, s.Seed) * 0.76;
            double cy = 0.12 + Noise.Hash01(i, 4, s.Seed) * 0.76;
            blobs.Add(new Blob(cx, cy, 0.06, 0.08, 0.78));
        }
        return blobs;
    }

    private static double Continents(int seed, List<Blob> blobs, double nx, double ny, double wx, double wz)
    {
        double best = -1.0;
        foreach (var b in blobs)
            best = Math.Max(best, (1.0 - Ellipse(nx, ny, b.Cx, b.Cy, b.Rx, b.Ry)) * b.Weight);

        double noise = Noise.Fbm(seed, wx * 0.055, wz * 0.055, 5) - 0.5;
        return best * 1.1 + noise * 0.9;
    }

    private static double Archipelago(int seed, double wx, double wz)
    {
        double islands = Noise.Fbm(seed, wx * 0.09, wz * 0.09, 4);
        double clusters = Noise.Fbm(seed + 9, wx * 0.03, wz * 0.03, 2) - 0.5;
        return islands + clusters * 0.35;
    }

    private static double InlandSea(int seed, double nx, double ny, double wx, double wz)
    {
        double d = Ellipse(nx, ny, 0.5, 0.5, 0.5, 0.5);
        double ring = 1.0 - Math.Abs(d - 0.62) / 0.38; // land is a ring; the middle is open water
        double noise = Noise.Fbm(seed, wx * 0.06, wz * 0.06, 5) - 0.5;
        return ring + noise * 0.9;
    }

    private static double Ellipse(double nx, double ny, double cx, double cy, double rx, double ry)
    {
        double dx = (nx - cx) / rx;
        double dy = (ny - cy) / ry;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Real worlds have less land near the poles; thin it out gradually.</summary>
    private static double PolarPenalty(int row, int h)
    {
        double lat = Math.Abs((row + 0.5) / h - 0.5) * 2.0;
        return Math.Max(0.0, lat - 0.55) * 0.9;
    }

    /// <summary>Sinks the last few tiles at the map edge so land never touches the border.</summary>
    private static double BorderPenalty(int col, int row, int w, int h)
    {
        int edge = Math.Min(Math.Min(col, w - 1 - col), Math.Min(row, h - 1 - row));
        return edge >= 4 ? 0.0 : (4 - edge) * 0.25;
    }
}
