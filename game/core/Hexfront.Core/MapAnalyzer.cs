namespace Hexfront.Core;

/// <summary>Numbers that describe how a generated map turned out, mostly about fairness between players.</summary>
public sealed record MapReport(
    double LandFraction,
    IReadOnlyDictionary<string, double> LandMix,
    IReadOnlyList<int> LandmassSizes,
    IReadOnlyList<double> StartQualities,
    double StartQualitySpread,
    int MinStartDistance,
    IReadOnlyList<int> TerritorySizes,
    double TerritoryShortfall,
    IReadOnlyList<string> Problems)
{
    public bool IsBalanced => Problems.Count == 0;
}

public static class MapAnalyzer
{
    // What counts as "fair enough". Tests and MapLab use the same limits.
    public const double MaxQualitySpread = 0.22;   // (best start - worst start) / average start
    public const double MaxTerritoryShortfall = 0.50; // the smallest territory may be at most this far below the average
    public const int MinStartSeparation = 8;       // hexes between any two starts

    public static MapReport Analyze(GameMap map, IReadOnlyList<HexCoord> starts)
    {
        var nb = GridOps.BuildNeighbors(map);
        int n = map.TileCount;
        int polarRows = MapGenerator.PolarRows(map.Height);

        // Land share and the mix of land types, measured on the playable map (the polar caps are left out).
        int playable = 0, land = 0;
        var mix = new Dictionary<string, int>();
        void Count(string key) => mix[key] = mix.GetValueOrDefault(key) + 1;
        for (int i = 0; i < n; i++)
        {
            int row = i / map.Width;
            if (row < polarRows || row >= map.Height - polarRows) continue;
            playable++;

            var t = map.GetByIndex(i);
            if (t.IsWater) continue;
            land++;
            Count(t.Terrain.ToString());
            if (t.Landform != Landform.Flat) Count(t.Landform.ToString());
            if (t.Feature != Feature.None) Count(t.Feature.ToString());
        }
        var landMix = mix.ToDictionary(kv => kv.Key, kv => land == 0 ? 0 : kv.Value / (double)land);

        bool IsMainland(int i)
        {
            int row = i / map.Width;
            return !map.GetByIndex(i).IsWater && row >= polarRows && row < map.Height - polarRows;
        }

        var (_, sizes) = GridOps.Components(nb, IsMainland);
        var landmasses = sizes.OrderByDescending(s => s).ToList();

        // How good is each start, and how far apart are they?
        var qualities = starts.Select(s => StartQuality(map, s)).ToList();
        double mean = qualities.Count == 0 ? 0 : qualities.Average();
        double qualitySpread = qualities.Count < 2 || mean <= 0 ? 0 : (qualities.Max() - qualities.Min()) / mean;

        int minDistance = int.MaxValue;
        for (int a = 0; a < starts.Count; a++)
            for (int b = a + 1; b < starts.Count; b++)
                minDistance = Math.Min(minDistance, starts[a].DistanceTo(starts[b]));
        if (minDistance == int.MaxValue) minDistance = 0;

        var territory = TerritorySizes(map, nb, starts);
        double territoryShortfall = TerritoryShortfall(territory);

        var problems = new List<string>();
        if (starts.Count == 0) problems.Add("no valid starting positions");
        if (qualitySpread > MaxQualitySpread) problems.Add($"start quality spread {qualitySpread:P0}");
        if (starts.Count > 1 && minDistance < MinStartSeparation) problems.Add($"starts only {minDistance} hexes apart");
        if (territoryShortfall > MaxTerritoryShortfall) problems.Add($"smallest territory {territoryShortfall:P0} below average");

        return new MapReport(
            land / (double)Math.Max(1, playable), landMix, landmasses, qualities, qualitySpread, minDistance,
            territory, territoryShortfall, problems);
    }

    /// <summary>How much land each start can walk to before anyone else (ties go to the earlier player).</summary>
    internal static int[] TerritorySizes(GameMap map, int[][] nb, IReadOnlyList<HexCoord> starts)
    {
        var owner = new int[map.TileCount];
        Array.Fill(owner, -1);
        var queue = new Queue<int>();
        for (int p = 0; p < starts.Count; p++)
        {
            int i = map.IndexOf(starts[p]);
            owner[i] = p;
            queue.Enqueue(i);
        }
        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            foreach (int next in nb[cur])
            {
                if (owner[next] != -1) continue;
                if (TerrainInfo.MoveCost(map.GetByIndex(next), UnitDomain.Land) == TerrainInfo.Impassable) continue;
                owner[next] = owner[cur];
                queue.Enqueue(next);
            }
        }

        var sizes = new int[starts.Count];
        foreach (int o in owner) if (o >= 0) sizes[o]++;
        return sizes;
    }

    /// <summary>0 when everyone has the average amount of land; 0.5 when the smallest has half the average.</summary>
    internal static double TerritoryShortfall(int[] sizes)
    {
        if (sizes.Length < 2) return 0;
        double mean = sizes.Average();
        return mean <= 0 ? 1 : (mean - sizes.Min()) / mean;
    }
    /// <summary>
    /// How good a spot is to build a first city: the food and production of the 37 tiles around it
    /// (nearer ones count more), a bonus for coast or lake access, a penalty for cramped ground.
    /// </summary>
    public static double StartQuality(GameMap map, HexCoord at)
    {
        double quality = 0;
        int usableLand = 0;
        bool waterAccess = false;

        foreach (var h in at.Range(3))
        {
            if (!map.Contains(h)) { quality -= 1; continue; }

            var tile = map[h];
            int d = at.DistanceTo(h);
            double weight = d <= 1 ? 1.0 : d == 2 ? 0.75 : 0.5;

            var (food, production) = TerrainInfo.Yield(tile);
            quality += weight * (food + 1.1 * production);

            if (TerrainInfo.MoveCost(tile, UnitDomain.Land) != TerrainInfo.Impassable) usableLand++;
            if (d == 1 && tile.Terrain is Terrain.Coast or Terrain.Lake) waterAccess = true;
        }

        if (waterAccess) quality += 4;
        if (usableLand < 12) quality -= (12 - usableLand) * 2;
        return quality;
    }
}
