namespace Hexfront.Core;

public sealed record GeneratedMap(GameMap Map, IReadOnlyList<HexCoord> StartPositions, MapReport Report);

/// <summary>
/// Builds a Civ 6-style map from settings: land shape, relief (hills and mountains), climate and biomes,
/// water kinds (coast, ocean, lakes), features, and finally balanced starting positions.
/// Deterministic: the same settings always give the same map.
/// </summary>
public static class MapGenerator
{
    // Tuning knobs. MapLab prints how these affect the maps; change them here.
    private const double DesertShare = 0.13;      // driest share of land that becomes desert (where warm enough)
    private const double PlainsShare = 0.42;      // next share of land that becomes plains; the rest is grassland
    private const double TundraColdness = 0.60;   // 0 = equator, 1 = pole
    private const double SnowColdness = 0.80;
    private const int MaxLakeSize = 12;

    public static int PolarRows(int height) => Math.Max(2, height / 20);

    public static GeneratedMap Generate(MapSettings settings) => new Builder(settings).Build();

    private sealed class Builder
    {
        private readonly MapSettings _s;
        private readonly int _w, _h, _n, _polarRows, _iceBand;
        private readonly int[][] _nb;
        private readonly bool[] _land;
        private readonly bool[] _polar;
        private readonly Terrain[] _terrain;
        private readonly Landform[] _landform;
        private readonly Feature[] _feature;
        private readonly double[] _rainRank; // 0 = driest land tile, 1 = wettest
        private int[] _distToWater = null!;
        private int[] _distToLand = null!;

        public Builder(MapSettings s)
        {
            _s = s;
            _w = s.Width;
            _h = s.Height;
            _n = _w * _h;
            _polarRows = PolarRows(_h);
            _iceBand = Math.Max(2, _h / 14);
            _nb = GridOps.BuildNeighbors(new GameMap(_w, _h));
            _land = new bool[_n];
            _polar = new bool[_n];
            _terrain = new Terrain[_n];
            _landform = new Landform[_n];
            _feature = new Feature[_n];
            _rainRank = new double[_n];

            for (int i = 0; i < _n; i++)
            {
                int row = i / _w;
                _polar[i] = row < _polarRows || row >= _h - _polarRows;
            }
        }

        public GeneratedMap Build()
        {
            ChooseLand(LandShapes.Build(_s));
            RemoveSpecks();
            _distToWater = GridOps.Distance(_nb, i => !_land[i]);
            _distToLand = GridOps.Distance(_nb, i => _land[i]);

            AssignRelief();
            AssignBiomes();
            ClassifyWater();
            PlaceFeatures();

            var map = new GameMap(_w, _h);
            for (int i = 0; i < _n; i++)
                map[map.CoordOf(i)] = new Tile(_terrain[i], _landform[i], _feature[i]);

            var starts = StartPlacement.Choose(map, _nb, _polar, _s.PlayerCount, _s.Seed);
            var report = MapAnalyzer.Analyze(map, starts);
            return new GeneratedMap(map, starts, report);
        }

        // ---- Geometry helpers ------------------------------------------------

        private double WorldX(int i) => (i % _w + 0.5 * ((i / _w) & 1)) * 1.7320508;
        private double WorldZ(int i) => (i / _w) * 1.5;

        /// <summary>0 at the equator (middle row), 1 at the poles.</summary>
        private double Latitude(int i) => Math.Abs((i / _w + 0.5) / _h - 0.5) * 2.0;

        // ---- Land and sea ----------------------------------------------------

        private void ChooseLand(double[] field)
        {
            var open = new List<int>();
            for (int i = 0; i < _n; i++) if (!_polar[i]) open.Add(i);

            // Highest "land-likeness" first; the index breaks ties so the order is always the same.
            open.Sort((a, b) =>
            {
                int c = field[b].CompareTo(field[a]);
                return c != 0 ? c : a.CompareTo(b);
            });

            int landCount = (int)(open.Count * LandShapes.TargetLand(_s.Type));
            double threshold = field[open[Math.Min(landCount, open.Count - 1)]];

            for (int i = 0; i < _n; i++) _land[i] = _polar[i] || field[i] > threshold;
        }

        /// <summary>Single stray land tiles look like mistakes; sink them.</summary>
        private void RemoveSpecks()
        {
            var (id, sizes) = GridOps.Components(_nb, i => _land[i] && !_polar[i]);
            for (int i = 0; i < _n; i++)
                if (id[i] >= 0 && sizes[id[i]] < 3) _land[i] = false;
        }

        // ---- Hills and mountains ---------------------------------------------

        private (double Mountains, double Hills) ReliefShares() => _s.Type switch
        {
            MapType.Archipelago => (0.05, 0.18),
            _ => (0.08, 0.21),
        };

        private void AssignRelief()
        {
            var land = new List<int>();
            var score = new double[_n];
            for (int i = 0; i < _n; i++)
            {
                if (!_land[i] || _polar[i]) continue;
                land.Add(i);

                // Mountains line up along ridges, and prefer the interior of a landmass.
                double ridge = 1.0 - Math.Abs(2.0 * Noise.Fbm(_s.Seed + 11, WorldX(i) * 0.06, WorldZ(i) * 0.06, 4) - 1.0);
                double interior = Math.Min(_distToWater[i], 6) / 6.0;
                double rough = Noise.Fbm(_s.Seed + 12, WorldX(i) * 0.2, WorldZ(i) * 0.2, 2) - 0.5;
                score[i] = ridge * ridge * 0.65 + interior * 0.35 + rough * 0.15;
            }

            land.Sort((a, b) =>
            {
                int c = score[b].CompareTo(score[a]);
                return c != 0 ? c : a.CompareTo(b);
            });

            var (mountainShare, hillShare) = ReliefShares();
            int mountains = (int)(land.Count * mountainShare);
            int hills = (int)(land.Count * hillShare);

            for (int k = 0; k < land.Count && k < mountains + hills; k++)
            {
                int i = land[k];
                bool wantMountain = k < mountains && _distToWater[i] >= 2; // no mountains right on the shore
                _landform[i] = wantMountain ? Landform.Mountains : Landform.Hills;
            }
        }

        // ---- Climate and biomes ----------------------------------------------

        private void AssignBiomes()
        {
            // Rainfall: noise, plus wetter near water and in the tropics, drier in the subtropical belt.
            var wet = new List<int>();
            var rain = new double[_n];
            for (int i = 0; i < _n; i++)
            {
                if (!_land[i] || _polar[i]) continue;
                double lat = Latitude(i);
                double noise = Noise.Fbm(_s.Seed + 53, WorldX(i) * 0.05, WorldZ(i) * 0.05, 4);
                double coastal = 0.20 * Math.Max(0.0, 1.0 - (_distToWater[i] - 1) / 5.0);
                double dry = 0.18 * Math.Max(0.0, 1.0 - Math.Abs(lat - 0.35) / 0.2);
                double tropical = 0.10 * Math.Max(0.0, 1.0 - lat / 0.3);
                rain[i] = noise + coastal - dry + tropical;
                wet.Add(i);
            }

            // Turn rainfall into a rank so "the driest 13% is desert" means what it says.
            wet.Sort((a, b) =>
            {
                int c = rain[a].CompareTo(rain[b]);
                return c != 0 ? c : a.CompareTo(b);
            });
            for (int k = 0; k < wet.Count; k++) _rainRank[wet[k]] = (k + 0.5) / wet.Count;

            for (int i = 0; i < _n; i++)
            {
                if (!_land[i]) continue;

                if (_polar[i]) { _terrain[i] = Terrain.Snow; continue; }

                double cold = Latitude(i) + (Noise.Fbm(_s.Seed + 31, WorldX(i) * 0.09, WorldZ(i) * 0.09, 3) - 0.5) * 0.18;
                double u = _rainRank[i];

                if (cold >= SnowColdness) _terrain[i] = Terrain.Snow;
                else if (cold >= TundraColdness) _terrain[i] = Terrain.Tundra;
                else if (u < DesertShare && cold < 0.65) _terrain[i] = Terrain.Desert; // no cold deserts
                else if (u < DesertShare + PlainsShare) _terrain[i] = Terrain.Plains;
                else _terrain[i] = Terrain.Grassland;
            }
        }

        // ---- Water kinds -----------------------------------------------------

        private void ClassifyWater()
        {
            for (int i = 0; i < _n; i++)
            {
                if (_land[i]) continue;
                int d = _distToLand[i];
                bool shallow = d == 1 || (d == 2 && Noise.Hash01(i % _w, i / _w, _s.Seed + 5) > 0.45);
                _terrain[i] = shallow ? Terrain.Coast : Terrain.Ocean;
            }

            // Water that can't reach the open ocean (the map's left edge is always ocean) is a lake if small.
            var openWater = new bool[_n];
            var queue = new Queue<int>();
            for (int row = 0; row < _h; row++)
            {
                int i = row * _w;
                if (!_land[i]) { openWater[i] = true; queue.Enqueue(i); }
            }
            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                foreach (int next in _nb[cur])
                {
                    if (_land[next] || openWater[next]) continue;
                    openWater[next] = true;
                    queue.Enqueue(next);
                }
            }

            var (id, sizes) = GridOps.Components(_nb, i => !_land[i] && !openWater[i]);
            for (int i = 0; i < _n; i++)
                if (id[i] >= 0 && sizes[id[i]] <= MaxLakeSize) _terrain[i] = Terrain.Lake;
        }

        // ---- Features --------------------------------------------------------

        private void PlaceFeatures()
        {
            for (int i = 0; i < _n; i++)
            {
                int col = i % _w, row = i / _w;
                double lat = Latitude(i);

                if (!_land[i])
                {
                    PlaceWaterFeature(i, col, row, lat);
                    continue;
                }

                if (_polar[i] || _landform[i] == Landform.Mountains) continue;
                var t = _terrain[i];
                double u = _rainRank[i];
                double fn = Noise.Fbm(_s.Seed + 71, WorldX(i) * 0.17, WorldZ(i) * 0.17, 3);

                bool fertile = t is Terrain.Grassland or Terrain.Plains;

                if (fertile && lat < 0.22 && u > 0.58 && fn > 0.54) _feature[i] = Feature.Jungle;
                else if (fertile && lat >= 0.12 && u > 0.35 && fn > 0.52) _feature[i] = Feature.Forest;
                else if (t == Terrain.Tundra && u > 0.50 && fn > 0.62) _feature[i] = Feature.Forest;
                else if (fertile && _landform[i] == Landform.Flat && u > 0.70 && _distToWater[i] <= 3 && lat < 0.65
                         && Noise.Fbm(_s.Seed + 83, WorldX(i) * 0.23, WorldZ(i) * 0.23, 3) > 0.58)
                    _feature[i] = Feature.Marsh;
            }

            PlaceOases();
        }

        private void PlaceWaterFeature(int i, int col, int row, double lat)
        {
            var t = _terrain[i];
            if (t == Terrain.Lake) return;

            // Sea ice fills the water next to the polar caps and thins out going toward the equator.
            int fromPole = row < _h / 2 ? row - _polarRows : (_h - 1 - _polarRows) - row;
            if (fromPole >= 0 && fromPole < _iceBand)
            {
                double chance = 0.85 * (1.0 - fromPole / (double)_iceBand);
                if (Noise.Hash01(col, row, _s.Seed + 17) < chance) { _feature[i] = Feature.Ice; return; }
            }

            // Coral reefs in warm shallows.
            if (t == Terrain.Coast && lat < 0.55 && Noise.Hash01(col, row, _s.Seed + 19) < 0.07)
                _feature[i] = Feature.Reef;
        }

        private void PlaceOases()
        {
            for (int i = 0; i < _n; i++)
            {
                if (_terrain[i] != Terrain.Desert || _landform[i] != Landform.Flat || _feature[i] != Feature.None) continue;
                if (Noise.Hash01(i % _w, i / _w, _s.Seed + 23) >= 0.04) continue;

                bool surroundedByDesert = _nb[i].Count(j => _land[j] && _terrain[j] == Terrain.Desert) >= 4;
                bool crowded = _nb[i].Any(j => _feature[j] == Feature.Oasis);
                if (surroundedByDesert && !crowded) _feature[i] = Feature.Oasis;
            }
        }
    }
}
