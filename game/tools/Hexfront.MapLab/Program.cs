using System.Globalization;
using Hexfront.Core;

// MapLab: generate lots of maps and show how balanced they are.
//
//   dotnet run --project tools/Hexfront.MapLab                    summary table over 60 seeds
//   dotnet run --project tools/Hexfront.MapLab -- 200             summary over 200 seeds
//   dotnet run --project tools/Hexfront.MapLab -- show Pangaea 42 4   draw one map (type seed players)

if (args.Length > 0 && args[0] == "show")
{
    var type = Enum.Parse<MapType>(args[1], ignoreCase: true);
    int seed = int.Parse(args[2]);
    int players = args.Length > 3 ? int.Parse(args[3]) : 4;
    Show(MapSettings.ForPlayers(type, seed, players));
    return;
}

int seeds = args.Length > 0 ? int.Parse(args[0]) : 60;
Summary(seeds);

static void Summary(int seeds)
{
    Console.WriteLine($"{seeds} seeds per row. Limits: quality spread <= {MapAnalyzer.MaxQualitySpread:P0}, " +
                      $"smallest territory at most {MapAnalyzer.MaxTerritoryShortfall:P0}, starts >= {MapAnalyzer.MinStartSeparation} apart.");
    Console.WriteLine();
    Console.WriteLine($"{"type",-12}{"plyrs",5}{"land",6}{"grass",6}{"plain",6}{"desrt",6}{"tund",6}{"hill",6}{"mtn",6}{"frst",6}{"jung",6}{"marsh",6}  {"qSprd avg/max",-14}{"terr gap",9}{"dist",6}{"fail",6}");

    var allProblems = new Dictionary<string, int>();
    foreach (var type in Enum.GetValues<MapType>())
    {
        foreach (int players in new[] { 2, 4, 6, 8 })
        {
            var reports = new List<MapReport>();
            for (int seed = 1; seed <= seeds; seed++)
                reports.Add(MapGenerator.Generate(MapSettings.ForPlayers(type, seed * 7919, players)).Report);

            double Mix(string key) => reports.Average(r => r.LandMix.GetValueOrDefault(key));
            int fails = reports.Count(r => !r.IsBalanced);
            foreach (var r in reports)
                foreach (var p in r.Problems)
                {
                    string kind = new string(p.TakeWhile(ch => !char.IsDigit(ch)).ToArray()).Trim();
                    allProblems[$"{type}/{players}: {kind}"] = allProblems.GetValueOrDefault($"{type}/{players}: {kind}") + 1;
                }

            Console.WriteLine(
                $"{type,-12}{players,5}{reports.Average(r => r.LandFraction),6:P0}" +
                $"{Mix("Grassland"),6:P0}{Mix("Plains"),6:P0}{Mix("Desert"),6:P0}{Mix("Tundra") + Mix("Snow"),6:P0}" +
                $"{Mix("Hills"),6:P0}{Mix("Mountains"),6:P0}{Mix("Forest"),6:P0}{Mix("Jungle"),6:P0}{Mix("Marsh"),6:P0}  " +
                $"{reports.Average(r => r.StartQualitySpread),6:P0}/{reports.Max(r => r.StartQualitySpread),-7:P0}" +
                $"{reports.Average(r => r.TerritoryShortfall),9:P0}" +
                $"{reports.Average(r => (double)r.MinStartDistance),6:F0}" +
                $"{(double)fails / reports.Count,6:P0}");
        }
    }

    if (allProblems.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine("Problems seen:");
        foreach (var kv in allProblems.OrderByDescending(kv => kv.Value).Take(12))
            Console.WriteLine($"  {kv.Value,4}x  {kv.Key}");
    }
}

static void Show(MapSettings s)
{
    var gen = MapGenerator.Generate(s);
    var map = gen.Map;
    var starts = gen.StartPositions.Select((h, i) => (h, i)).ToDictionary(x => x.h, x => x.i + 1);

    for (int row = 0; row < map.Height; row++)
    {
        var line = new char[map.Width + 1];
        Array.Fill(line, ' ');
        for (int col = 0; col < map.Width; col++)
        {
            var h = HexCoord.FromOffset(col, row);
            line[col + (row & 1)] = starts.TryGetValue(h, out int n) ? (char)('0' + n) : Glyph(map[h]);
        }
        Console.WriteLine(new string(line));
    }

    var r = gen.Report;
    Console.WriteLine();
    Console.WriteLine($"{s.Type}, seed {s.Seed}, {s.Width}x{s.Height}, {s.PlayerCount} players");
    Console.WriteLine($"land {r.LandFraction:P0}; landmasses {string.Join(", ", r.LandmassSizes.Take(8))}");
    Console.WriteLine("start quality: " + string.Join(", ", r.StartQualities.Select(q => q.ToString("F0", CultureInfo.InvariantCulture)))
                      + $"  (spread {r.StartQualitySpread:P0})");
    Console.WriteLine($"territory: {string.Join(", ", r.TerritorySizes)}  (smallest is {r.TerritoryShortfall:P0} below average); closest starts {r.MinStartDistance} apart");
    Console.WriteLine(r.IsBalanced ? "balanced" : "PROBLEMS: " + string.Join("; ", r.Problems));
    Console.WriteLine("legend: ~ ocean  - coast  o lake  * ice  + reef | \" grass  . plains  : desert  , tundra  # snow | n hills  M mountains  f forest  j jungle  m marsh  @ oasis | 1-8 starts");
}

static char Glyph(Tile t)
{
    if (t.IsWater)
    {
        if (t.Feature == Feature.Ice) return '*';
        if (t.Feature == Feature.Reef) return '+';
        return t.Terrain switch { Terrain.Ocean => '~', Terrain.Lake => 'o', _ => '-' };
    }
    if (t.Landform == Landform.Mountains) return 'M';
    return t.Feature switch
    {
        Feature.Forest => 'f',
        Feature.Jungle => 'j',
        Feature.Marsh => 'm',
        Feature.Oasis => '@',
        _ => t.Landform == Landform.Hills
            ? 'n'
            : t.Terrain switch { Terrain.Grassland => '"', Terrain.Plains => '.', Terrain.Desert => ':', Terrain.Tundra => ',', _ => '#' },
    };
}
