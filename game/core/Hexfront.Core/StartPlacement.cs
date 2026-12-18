namespace Hexfront.Core;

/// <summary>
/// Chooses fair starting positions: spread players over the big landmasses in proportion to their size,
/// prefer spots of similar quality, and keep everyone far apart. Tries many arrangements and keeps the best.
/// </summary>
internal static class StartPlacement
{
    private const int Attempts = 40;
    private const int MinLandmassSize = 30;

    private readonly record struct Candidate(int Index, HexCoord Hex, int Landmass, double Quality);

    public static List<HexCoord> Choose(GameMap map, int[][] nb, bool[] polar, int players, int seed)
    {
        int w = map.Width, h = map.Height;

        var (landmassOf, sizes) = GridOps.Components(nb, i => !map.GetByIndex(i).IsWater && !polar[i]);

        var candidates = new List<Candidate>();
        for (int i = 0; i < map.TileCount; i++)
        {
            if (landmassOf[i] < 0 || sizes[landmassOf[i]] < MinLandmassSize) continue;

            var tile = map.GetByIndex(i);
            // Civ-style start bias: open fertile ground, not mountains, deserts, tundra or woods.
            if (tile.Terrain is not (Terrain.Grassland or Terrain.Plains)) continue;
            if (tile.Landform == Landform.Mountains || tile.Feature != Feature.None) continue;

            int col = i % w, row = i / w;
            if (Math.Min(Math.Min(col, w - 1 - col), Math.Min(row, h - 1 - row)) < 4) continue;

            var hex = map.CoordOf(i);
            candidates.Add(new Candidate(i, hex, landmassOf[i], MapAnalyzer.StartQuality(map, hex)));
        }
        if (candidates.Count == 0) return new List<HexCoord>();

        var counts = AllocatePlayers(candidates, sizes, players);

        // Aim for a typical good start, not the single best one, so nobody is far above or below.
        var wanted = candidates.Where(c => counts.GetValueOrDefault(c.Landmass) > 0).Select(c => c.Quality).OrderBy(q => q).ToList();
        double target = wanted.Count == 0 ? 0 : wanted[(int)(wanted.Count * 0.6)];

        List<Candidate>? best = null;
        double bestScore = double.MinValue;
        for (int attempt = 0; attempt < Attempts; attempt++)
        {
            var chosen = TryArrangement(candidates, counts, target, seed, attempt);
            if (chosen.Count < players) continue;

            double score = Score(map, nb, chosen);
            if (score > bestScore) { bestScore = score; best = chosen; }
        }

        // Fallback if no arrangement placed everyone: ignore landmass quotas.
        best ??= TryArrangement(candidates, new Dictionary<int, int> { [candidates[0].Landmass] = players }, target, seed, 0);
        best = Refine(map, nb, candidates, best);
        return best.Select(c => c.Hex).ToList();
    }

    /// <summary>Higher is fairer: far apart, similar quality, similar amounts of land.</summary>
    private static double Score(GameMap map, int[][] nb, List<Candidate> chosen)
    {
        double mean = chosen.Average(c => c.Quality);
        double spread = mean <= 0 ? 1 : (chosen.Max(c => c.Quality) - chosen.Min(c => c.Quality)) / mean;

        int minDistance = int.MaxValue;
        for (int a = 0; a < chosen.Count; a++)
            for (int b = a + 1; b < chosen.Count; b++)
                minDistance = Math.Min(minDistance, chosen[a].Hex.DistanceTo(chosen[b].Hex));
        if (minDistance == int.MaxValue) minDistance = 99;

        var territory = MapAnalyzer.TerritorySizes(map, nb, chosen.Select(c => c.Hex).ToList());
        double shortfall = MapAnalyzer.TerritoryShortfall(territory);

        return Math.Min(minDistance, 20) - 40.0 * spread - 25.0 * shortfall;
    }

    /// <summary>Hill climbing: try moving each start to another spot on its landmass; keep moves that make things fairer.</summary>
    private static List<Candidate> Refine(GameMap map, int[][] nb, List<Candidate> all, List<Candidate> start)
    {
        var current = new List<Candidate>(start);
        double currentScore = Score(map, nb, current);

        for (int pass = 0; pass < 3; pass++)
        {
            bool improved = false;
            for (int k = 0; k < current.Count; k++)
            {
                var pool = all.Where(c => c.Landmass == current[k].Landmass && !current.Contains(c)).ToList();
                int step = Math.Max(1, pool.Count / 60); // sample, so big landmasses stay fast
                for (int j = pass % step; j < pool.Count; j += step)
                {
                    var trial = new List<Candidate>(current) { [k] = pool[j] };
                    double s = Score(map, nb, trial);
                    if (s > currentScore + 1e-9)
                    {
                        current = trial;
                        currentScore = s;
                        improved = true;
                    }
                }
            }
            if (!improved) break;
        }
        return current;
    }

    /// <summary>How many players start on each landmass: proportional to size (largest remainder method).</summary>
    private static Dictionary<int, int> AllocatePlayers(List<Candidate> candidates, List<int> sizes, int players)
    {
        var usable = candidates.Select(c => c.Landmass).Distinct().OrderBy(id => id).ToList();
        int largest = usable.Max(id => sizes[id]);
        usable = usable.Where(id => sizes[id] >= largest * 0.25).ToList();

        double total = usable.Sum(id => (double)sizes[id]);
        var counts = new Dictionary<int, int>();
        var remainders = new List<(int Id, double Rem)>();
        int assigned = 0;
        foreach (int id in usable)
        {
            double quota = players * sizes[id] / total;
            counts[id] = (int)quota;
            assigned += counts[id];
            remainders.Add((id, quota - counts[id]));
        }

        foreach (var (id, _) in remainders.OrderByDescending(r => r.Rem).ThenBy(r => r.Id))
        {
            if (assigned >= players) break;
            counts[id]++;
            assigned++;
        }
        return counts;
    }

    private static List<Candidate> TryArrangement(
        List<Candidate> all, Dictionary<int, int> counts, double target, int seed, int attempt)
    {
        var chosen = new List<Candidate>();

        foreach (var (landmass, count) in counts.OrderBy(kv => kv.Key))
        {
            if (count <= 0) continue;
            var mine = all.Where(c => c.Landmass == landmass).ToList();

            // Prefer spots close to the target quality; widen the band if there aren't enough.
            var pool = mine.Where(c => c.Quality >= target * 0.85 && c.Quality <= target * 1.2).ToList();
            if (pool.Count < count * 4) pool = mine.Where(c => c.Quality >= target * 0.7 && c.Quality <= target * 1.4).ToList();
            if (pool.Count < count * 2) pool = mine;
            if (pool.Count == 0) continue;

            var group = new List<Candidate>
            {
                pool[(int)(Noise.Hash((int)landmass, attempt, seed + 41) % (uint)pool.Count)],
            };

            while (group.Count < count)
            {
                Candidate? next = null;
                int bestDistance = -1;
                double bestFit = double.MaxValue;
                foreach (var c in pool)
                {
                    if (group.Contains(c)) continue;
                    int d = group.Min(g => g.Hex.DistanceTo(c.Hex));
                    double fit = Math.Abs(c.Quality - target);
                    if (d > bestDistance || (d == bestDistance && fit < bestFit))
                    {
                        next = c;
                        bestDistance = d;
                        bestFit = fit;
                    }
                }
                if (next is null) break;
                group.Add(next.Value);
            }
            chosen.AddRange(group);
        }
        return chosen;
    }
}
