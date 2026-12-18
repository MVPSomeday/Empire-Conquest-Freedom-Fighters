namespace Hexfront.Core;

public sealed record GeneratedMap(GameMap Map, IReadOnlyList<HexCoord> StartPositions);

/// <summary>
/// Builds a map from a seed. Uses only integer hashing and basic arithmetic (no sin/cos),
/// so the same seed gives the same map on every machine.
/// </summary>
public static class MapGenerator
{
    private const double SeaLevel = 0.46;
    private const double CoastBand = 0.40;

    public static GeneratedMap Generate(int seed, int width, int height, int playerCount)
    {
        var map = new GameMap(width, height);

        for (int row = 0; row < height; row++)
        {
            for (int col = 0; col < width; col++)
            {
                double elevation = Elevation(seed, col, row, width, height);
                double moisture = Fbm(seed + 101, col * 0.11, row * 0.11, 3);
                double detail = Fbm(seed + 202, col * 0.35, row * 0.35, 2);
                map[HexCoord.FromOffset(col, row)] = MakeTile(elevation, moisture, detail);
            }
        }

        // Anything shallow-looking that isn't next to land becomes deep ocean; deep water next to land becomes coast.
        for (int i = 0; i < map.TileCount; i++)
        {
            var h = map.CoordOf(i);
            var tile = map[h];
            if (!TerrainInfo.IsWater(tile.Terrain)) continue;

            bool nextToLand = map.NeighborsOf(h).Any(n => !TerrainInfo.IsWater(map[n].Terrain));
            if (nextToLand) map[h] = new Tile(Terrain.Coast, 1);
            else if (tile.Terrain == Terrain.Coast) map[h] = new Tile(Terrain.DeepOcean, 0);
        }

        return new GeneratedMap(map, ChooseStartPositions(map, seed, playerCount));
    }

    private static double Elevation(int seed, int col, int row, int width, int height)
    {
        // Low-frequency noise makes continents; detail noise roughens coasts and adds hills.
        double continent = Fbm(seed, col * 0.06, row * 0.06, 4);
        double detail = Fbm(seed + 7, col * 0.2, row * 0.2, 3);
        double e = continent * 0.8 + detail * 0.2;

        // Push the map border toward ocean so land doesn't touch the edge.
        double nx = (col + 0.5) / width;
        double ny = (row + 0.5) / height;
        double edge = Math.Min(Math.Min(nx, 1 - nx), Math.Min(ny, 1 - ny));
        double falloff = Math.Clamp(edge / 0.14, 0.0, 1.0);
        falloff = falloff * falloff * (3 - 2 * falloff);

        return e * (0.3 + 0.7 * falloff);
    }

    private static Tile MakeTile(double elevation, double moisture, double detail)
    {
        if (elevation < SeaLevel)
            return elevation < CoastBand ? new Tile(Terrain.DeepOcean, 0) : new Tile(Terrain.Coast, 1);

        if (elevation > 0.70) return new Tile(Terrain.Mountains, 5);
        if (elevation > 0.61) return new Tile(Terrain.Hills, 3);

        if (moisture < 0.36) return new Tile(Terrain.Desert, 2);
        if (moisture > 0.52 && detail > 0.50) return new Tile(Terrain.Forest, 2);
        return moisture < 0.5 ? new Tile(Terrain.Plains, 2) : new Tile(Terrain.Grassland, 2);
    }

    /// <summary>Spreads starts out: first one is pseudo-random, each next one is as far as possible from the others.</summary>
    private static List<HexCoord> ChooseStartPositions(GameMap map, int seed, int count)
    {
        var candidates = new List<HexCoord>();
        for (int i = 0; i < map.TileCount; i++)
        {
            var h = map.CoordOf(i);
            var t = map[h].Terrain;
            if (t is not (Terrain.Grassland or Terrain.Plains)) continue;

            // Needs room for the starting units: several walkable land neighbors.
            int roomy = h.Range(2).Count(n => map.Contains(n) && TerrainInfo.MoveCost(map[n].Terrain, UnitDomain.Land) > 0);
            if (roomy >= 12) candidates.Add(h);
        }

        var starts = new List<HexCoord>();
        if (candidates.Count == 0) return starts;

        uint pick = Hash(seed, candidates.Count, 99);
        starts.Add(candidates[(int)(pick % (uint)candidates.Count)]);

        while (starts.Count < count)
        {
            HexCoord? best = null;
            int bestDist = -1;
            foreach (var c in candidates)
            {
                int d = starts.Min(s => s.DistanceTo(c));
                if (d > bestDist) { bestDist = d; best = c; }
            }
            if (best is null) break;
            starts.Add(best.Value);
        }

        return starts;
    }

    // ---- Noise -------------------------------------------------------------

    private static uint Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)seed * 0x9E3779B1u;
            h ^= (uint)x * 0x27D4EB2Du;
            h ^= (uint)y * 0x165667B1u;
            h ^= h >> 15;
            h *= 0x85EBCA6Bu;
            h ^= h >> 13;
            h *= 0xC2B2AE35u;
            h ^= h >> 16;
            return h;
        }
    }

    private static double Lattice(int x, int y, int seed) => (Hash(x, y, seed) & 0xFFFFFF) / (double)0x1000000;

    private static double ValueNoise(int seed, double x, double y)
    {
        int x0 = (int)Math.Floor(x);
        int y0 = (int)Math.Floor(y);
        double fx = x - x0;
        double fy = y - y0;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);

        double a = Lattice(x0, y0, seed);
        double b = Lattice(x0 + 1, y0, seed);
        double c = Lattice(x0, y0 + 1, seed);
        double d = Lattice(x0 + 1, y0 + 1, seed);
        return (a + (b - a) * fx) + ((c + (d - c) * fx) - (a + (b - a) * fx)) * fy;
    }

    /// <summary>Fractal noise in [0, 1).</summary>
    private static double Fbm(int seed, double x, double y, int octaves)
    {
        double sum = 0, amp = 1, total = 0, freq = 1;
        for (int o = 0; o < octaves; o++)
        {
            sum += ValueNoise(seed + o * 131, x * freq, y * freq) * amp;
            total += amp;
            amp *= 0.5;
            freq *= 2.0;
        }
        return sum / total;
    }
}
