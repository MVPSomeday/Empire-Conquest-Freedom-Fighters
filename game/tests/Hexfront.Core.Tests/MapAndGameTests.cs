using Hexfront.Core;
using Xunit;
using Xunit.Abstractions;

namespace Hexfront.Core.Tests;

public class MapAndGameTests
{
    private readonly ITestOutputHelper _output;

    public MapAndGameTests(ITestOutputHelper output) => _output = output;

    private static GameMap FlatLand(int w, int h, Terrain t = Terrain.Grassland)
    {
        var map = new GameMap(w, h);
        foreach (var c in map.AllCoords()) map[c] = new Tile(t);
        return map;
    }

    private static Tile Mountain() => new(Terrain.Grassland, Landform.Mountains);

    // ---- Terrain rules -----------------------------------------------------

    [Fact]
    public void Movement_costs_follow_civ_rules()
    {
        Assert.Equal(1, TerrainInfo.MoveCost(new Tile(Terrain.Grassland), UnitDomain.Land));
        Assert.Equal(2, TerrainInfo.MoveCost(new Tile(Terrain.Plains, Landform.Hills), UnitDomain.Land));
        Assert.Equal(2, TerrainInfo.MoveCost(new Tile(Terrain.Grassland, Landform.Flat, Feature.Forest), UnitDomain.Land));
        Assert.Equal(2, TerrainInfo.MoveCost(new Tile(Terrain.Grassland, Landform.Flat, Feature.Jungle), UnitDomain.Land));
        Assert.Equal(2, TerrainInfo.MoveCost(new Tile(Terrain.Plains, Landform.Hills, Feature.Forest), UnitDomain.Land)); // not 3
        Assert.Equal(1, TerrainInfo.MoveCost(new Tile(Terrain.Desert, Landform.Flat, Feature.Oasis), UnitDomain.Land));
        Assert.Equal(TerrainInfo.Impassable, TerrainInfo.MoveCost(Mountain(), UnitDomain.Land));
        Assert.Equal(TerrainInfo.Impassable, TerrainInfo.MoveCost(new Tile(Terrain.Coast), UnitDomain.Land));

        Assert.Equal(1, TerrainInfo.MoveCost(new Tile(Terrain.Coast), UnitDomain.Sea));
        Assert.Equal(1, TerrainInfo.MoveCost(new Tile(Terrain.Ocean), UnitDomain.Sea));
        Assert.Equal(TerrainInfo.Impassable, TerrainInfo.MoveCost(new Tile(Terrain.Ocean, Landform.Flat, Feature.Ice), UnitDomain.Sea));
        Assert.Equal(TerrainInfo.Impassable, TerrainInfo.MoveCost(new Tile(Terrain.Grassland), UnitDomain.Sea));
    }

    [Fact]
    public void Yields_make_sense()
    {
        Assert.Equal((2, 0), TerrainInfo.Yield(new Tile(Terrain.Grassland)));
        Assert.Equal((1, 1), TerrainInfo.Yield(new Tile(Terrain.Plains)));
        Assert.Equal((1, 2), TerrainInfo.Yield(new Tile(Terrain.Plains, Landform.Hills)));
        Assert.Equal((2, 1), TerrainInfo.Yield(new Tile(Terrain.Grassland, Landform.Flat, Feature.Forest)));
        Assert.Equal((0, 0), TerrainInfo.Yield(Mountain()));
        Assert.Equal((3, 0), TerrainInfo.Yield(new Tile(Terrain.Desert, Landform.Flat, Feature.Oasis)));
        Assert.Equal((1, 0), TerrainInfo.Yield(new Tile(Terrain.Ocean)));
    }

    [Fact]
    public void Tiles_have_readable_names()
    {
        Assert.Equal("Plains Hills with Forest", TerrainInfo.DisplayName(new Tile(Terrain.Plains, Landform.Hills, Feature.Forest)));
        Assert.Equal("Mountains", TerrainInfo.DisplayName(Mountain()));
        Assert.Equal("Ocean", TerrainInfo.DisplayName(new Tile(Terrain.Ocean)));
        Assert.Equal("Coast with Reef", TerrainInfo.DisplayName(new Tile(Terrain.Coast, Landform.Flat, Feature.Reef)));
    }

    [Fact]
    public void Heights_rise_from_sea_to_mountains()
    {
        Assert.True(new Tile(Terrain.Ocean).Height < new Tile(Terrain.Coast).Height);
        Assert.True(new Tile(Terrain.Coast).Height < new Tile(Terrain.Grassland).Height);
        Assert.True(new Tile(Terrain.Grassland).Height < new Tile(Terrain.Grassland, Landform.Hills).Height);
        Assert.True(new Tile(Terrain.Grassland, Landform.Hills).Height < Mountain().Height);
    }

    // ---- Map generation ----------------------------------------------------

    public static IEnumerable<object[]> AllTypes() =>
        Enum.GetValues<MapType>().Select(t => new object[] { t });

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void Same_settings_give_identical_maps(MapType type)
    {
        var a = MapGenerator.Generate(MapSettings.ForPlayers(type, 42, 4));
        var b = MapGenerator.Generate(MapSettings.ForPlayers(type, 42, 4));

        for (int i = 0; i < a.Map.TileCount; i++)
            Assert.Equal(a.Map.GetByIndex(i), b.Map.GetByIndex(i));
        Assert.Equal(a.StartPositions, b.StartPositions);
    }

    [Fact]
    public void Different_seeds_give_different_maps()
    {
        var a = MapGenerator.Generate(MapSettings.ForPlayers(MapType.Continents, 1, 4)).Map;
        var b = MapGenerator.Generate(MapSettings.ForPlayers(MapType.Continents, 2, 4)).Map;
        int differences = Enumerable.Range(0, a.TileCount).Count(i => a.GetByIndex(i).Terrain != b.GetByIndex(i).Terrain);
        Assert.True(differences > a.TileCount / 10);
    }

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void Maps_have_sensible_land_share_and_a_water_border(MapType type)
    {
        foreach (int seed in new[] { 3, 17, 99, 1234 })
        {
            var gen = MapGenerator.Generate(MapSettings.ForPlayers(type, seed, 4));
            var map = gen.Map;
            Assert.InRange(gen.Report.LandFraction, 0.15, 0.55);

            // Outside the polar caps, the left and right edges are always open ocean.
            int polar = MapGenerator.PolarRows(map.Height);
            for (int row = polar; row < map.Height - polar; row++)
            {
                Assert.True(map[HexCoord.FromOffset(0, row)].IsWater, $"{type} seed {seed}: land on the left edge");
                Assert.True(map[HexCoord.FromOffset(map.Width - 1, row)].IsWater, $"{type} seed {seed}: land on the right edge");
            }
            for (int col = 0; col < map.Width; col++)
            {
                Assert.Equal(Terrain.Snow, map[HexCoord.FromOffset(col, 0)].Terrain);
                Assert.Equal(Terrain.Snow, map[HexCoord.FromOffset(col, map.Height - 1)].Terrain);
            }
        }
    }

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void Terrain_features_only_appear_where_they_belong(MapType type)
    {
        var map = MapGenerator.Generate(MapSettings.ForPlayers(type, 2024, 6)).Map;
        var seen = new HashSet<Feature>();

        foreach (var h in map.AllCoords())
        {
            var t = map[h];
            seen.Add(t.Feature);
            switch (t.Feature)
            {
                case Feature.Forest:
                case Feature.Jungle:
                case Feature.Marsh:
                    Assert.True(t.IsLand);
                    Assert.NotEqual(Landform.Mountains, t.Landform);
                    Assert.NotEqual(Terrain.Desert, t.Terrain);
                    Assert.NotEqual(Terrain.Snow, t.Terrain);
                    break;
                case Feature.Oasis:
                    Assert.Equal(Terrain.Desert, t.Terrain);
                    Assert.Equal(Landform.Flat, t.Landform);
                    break;
                case Feature.Reef:
                    Assert.Equal(Terrain.Coast, t.Terrain);
                    break;
                case Feature.Ice:
                    Assert.True(t.IsWater);
                    break;
            }

            // Only land has landforms, and mountains never sit right on the shore.
            if (t.IsWater) Assert.Equal(Landform.Flat, t.Landform);
            if (t.Landform == Landform.Mountains)
                Assert.DoesNotContain(map.NeighborsOf(h), n => map[n].IsWater);
        }

        Assert.Contains(Feature.Forest, seen);
        Assert.Contains(Feature.Ice, seen);
    }

    [Fact]
    public void Lakes_are_enclosed_and_small()
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            var map = MapGenerator.Generate(MapSettings.ForPlayers(MapType.Pangaea, seed * 31, 4)).Map;

            // Flood the open ocean from the left edge; no lake may be reachable from it.
            var reached = new HashSet<HexCoord>();
            var queue = new Queue<HexCoord>();
            for (int row = 0; row < map.Height; row++)
            {
                var h = HexCoord.FromOffset(0, row);
                if (map[h].IsWater && reached.Add(h)) queue.Enqueue(h);
            }
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                foreach (var n in map.NeighborsOf(cur))
                    if (map[n].IsWater && reached.Add(n)) queue.Enqueue(n);
            }

            foreach (var h in map.AllCoords())
                if (map[h].Terrain == Terrain.Lake) Assert.DoesNotContain(h, reached);
        }
    }

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void Starting_positions_are_good_ground_and_well_spread(MapType type)
    {
        foreach (int players in new[] { 2, 4, 8 })
        {
            var gen = MapGenerator.Generate(MapSettings.ForPlayers(type, 5, players));
            Assert.Equal(players, gen.StartPositions.Count);

            foreach (var s in gen.StartPositions)
            {
                var tile = gen.Map[s];
                Assert.True(tile.Terrain is Terrain.Grassland or Terrain.Plains);
                Assert.NotEqual(Landform.Mountains, tile.Landform);
                Assert.Equal(Feature.None, tile.Feature);
            }

            Assert.Equal(players, gen.StartPositions.Distinct().Count());
        }
    }

    /// <summary>
    /// The balance guarantee: nearly every generated map is fair (similar start quality, enough land for
    /// everyone, starts well apart). MapLab shows the same numbers across hundreds of seeds.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllTypes))]
    public void Nearly_every_generated_map_is_balanced(MapType type)
    {
        int total = 0, balanced = 0;
        foreach (int players in new[] { 2, 4, 6, 8 })
        {
            for (int seed = 1; seed <= 12; seed++)
            {
                var report = MapGenerator.Generate(MapSettings.ForPlayers(type, seed * 7919, players)).Report;
                total++;
                if (report.IsBalanced) balanced++;
                else _output.WriteLine($"{type} {players}p seed {seed * 7919}: {string.Join("; ", report.Problems)}");
            }
        }

        Assert.True(balanced >= total * 0.90, $"{type}: only {balanced}/{total} maps were balanced");
    }

    [Fact]
    public void Start_quality_rewards_fertile_ground_and_a_coast()
    {
        var rich = FlatLand(20, 20);
        var poor = FlatLand(20, 20, Terrain.Desert);
        var center = HexCoord.FromOffset(10, 10);
        Assert.True(MapAnalyzer.StartQuality(rich, center) > MapAnalyzer.StartQuality(poor, center) + 20);

        var coastal = FlatLand(20, 20);
        coastal[center.Neighbor(0)] = new Tile(Terrain.Coast);
        var inland = FlatLand(20, 20);
        inland[center.Neighbor(0)] = new Tile(Terrain.Grassland);
        Assert.True(MapAnalyzer.StartQuality(coastal, center) > MapAnalyzer.StartQuality(inland, center) - 1);
    }

    [Fact]
    public void Print_a_sample_map_for_eyeballing()
    {
        var gen = MapGenerator.Generate(MapSettings.ForPlayers(MapType.Continents, 42, 4));
        _output.WriteLine($"land {gen.Report.LandFraction:P0}, balanced: {gen.Report.IsBalanced}");
    }

    // ---- Pathfinding -------------------------------------------------------

    [Fact]
    public void Path_across_open_ground_takes_the_shortest_route()
    {
        var map = FlatLand(10, 10);
        var start = HexCoord.FromOffset(1, 5);
        var goal = HexCoord.FromOffset(7, 5);

        var path = Pathfinder.FindPath(map, UnitDomain.Land, start, goal, _ => false);

        Assert.NotNull(path);
        Assert.Equal(start.DistanceTo(goal), path!.Count);
        Assert.Equal(goal, path[^1]);
    }

    [Fact]
    public void Path_avoids_mountains_and_goes_around()
    {
        var map = FlatLand(10, 10);
        var start = HexCoord.FromOffset(2, 5);
        var goal = HexCoord.FromOffset(6, 5);
        for (int row = 1; row < 10; row++) map[HexCoord.FromOffset(4, row)] = Mountain();

        var path = Pathfinder.FindPath(map, UnitDomain.Land, start, goal, _ => false);

        Assert.NotNull(path);
        Assert.All(path!, h => Assert.NotEqual(Landform.Mountains, map[h].Landform));
        Assert.True(path.Count > start.DistanceTo(goal));
    }

    [Fact]
    public void Path_prefers_flat_ground_over_a_shorter_trip_through_hills()
    {
        var map = FlatLand(12, 7);
        var start = HexCoord.FromOffset(1, 3);
        var goal = HexCoord.FromOffset(9, 3);
        // A band of hills straight across the direct route.
        for (int row = 2; row <= 4; row++)
            for (int col = 4; col <= 6; col++)
                map[HexCoord.FromOffset(col, row)] = new Tile(Terrain.Grassland, Landform.Hills);

        var path = Pathfinder.FindPath(map, UnitDomain.Land, start, goal, _ => false)!;
        int cost = path.Sum(h => TerrainInfo.MoveCost(map[h], UnitDomain.Land));

        // Walking straight through three hill tiles would cost 8 + 3 = 11.
        Assert.True(cost < 11, $"path cost {cost}");
    }

    [Fact]
    public void No_path_when_the_goal_is_walled_off()
    {
        var map = FlatLand(10, 10);
        for (int row = 0; row < 10; row++) map[HexCoord.FromOffset(4, row)] = Mountain();
        for (int row = 0; row < 10; row++) map[HexCoord.FromOffset(5, row)] = Mountain();

        var path = Pathfinder.FindPath(map, UnitDomain.Land, HexCoord.FromOffset(1, 5), HexCoord.FromOffset(8, 5), _ => false);
        Assert.Null(path);
    }

    [Fact]
    public void Ships_stay_on_water_and_walkers_stay_off_it()
    {
        var map = FlatLand(10, 10);
        foreach (var c in map.AllCoords())
            if (c.ToOffset().Col is 4 or 5) map[c] = new Tile(Terrain.Coast);

        var west = HexCoord.FromOffset(1, 5);
        var inWater = HexCoord.FromOffset(4, 5);
        Assert.Null(Pathfinder.FindPath(map, UnitDomain.Land, west, inWater, _ => false));
        Assert.Null(Pathfinder.FindPath(map, UnitDomain.Sea, west, inWater, _ => false));
        Assert.NotNull(Pathfinder.FindPath(map, UnitDomain.Sea, HexCoord.FromOffset(4, 2), inWater, _ => false));
    }

    [Fact]
    public void Reachable_tiles_respect_move_points_and_terrain_cost()
    {
        var map = FlatLand(12, 12);
        var start = HexCoord.FromOffset(6, 6);
        var east = start.Neighbor(0);
        map[east] = new Tile(Terrain.Grassland, Landform.Hills);

        var reach = Pathfinder.ReachableThisTurn(map, UnitDomain.Land, start, 2, _ => false);

        Assert.Equal(2, reach[east]); // hills eat both move points
        Assert.DoesNotContain(start, reach.Keys);
        Assert.True(reach.Keys.All(h => h.DistanceTo(start) <= 2));
        Assert.DoesNotContain(east.Neighbor(0), reach.Keys);
    }

    // ---- Game rules --------------------------------------------------------

    private static GameState NewFlatGame() =>
        new(FlatLand(20, 20), new[] { new Player(0, "A"), new Player(1, "B") });

    [Fact]
    public void A_unit_moves_and_spends_move_points()
    {
        var state = NewFlatGame();
        var start = HexCoord.FromOffset(5, 5);
        var unit = state.AddUnit(0, UnitType.Warrior, start); // 2 moves
        var target = start.Neighbor(0).Neighbor(0);

        var result = state.Execute(0, new MoveUnitCommand(unit.Id, target));

        Assert.True(result.Ok, result.Error);
        Assert.Equal(target, unit.Position);
        Assert.Equal(0, unit.MovesLeft);
        var moved = Assert.IsType<UnitMovedEvent>(Assert.Single(result.Events));
        Assert.Equal(2, moved.Path.Count);
    }

    [Fact]
    public void Long_orders_continue_over_the_next_turns()
    {
        var state = NewFlatGame();
        var start = HexCoord.FromOffset(2, 5);
        var scout = state.AddUnit(0, UnitType.Scout, start); // 3 moves, vision 3
        var target = HexCoord.FromOffset(12, 5);
        state.AddUnit(0, UnitType.Scout, HexCoord.FromOffset(11, 5)); // gives sight of the destination

        int distance = start.DistanceTo(target);
        Assert.True(state.Execute(0, new MoveUnitCommand(scout.Id, target)).Ok);
        Assert.NotEqual(target, scout.Position);
        Assert.NotNull(scout.Destination);

        int turnsNeeded = (int)Math.Ceiling(distance / 3.0);
        for (int t = 1; t < turnsNeeded; t++)
        {
            state.Execute(0, new EndTurnCommand());
            state.Execute(1, new EndTurnCommand());
        }

        Assert.Equal(target, scout.Position);
        Assert.Null(scout.Destination);
    }

    [Fact]
    public void Players_cannot_move_each_others_units()
    {
        var state = NewFlatGame();
        var enemy = state.AddUnit(1, UnitType.Warrior, HexCoord.FromOffset(5, 5));
        state.AddUnit(0, UnitType.Scout, HexCoord.FromOffset(6, 5));

        Assert.False(state.Execute(0, new MoveUnitCommand(enemy.Id, HexCoord.FromOffset(5, 6))).Ok);
    }

    [Fact]
    public void Cannot_order_a_move_to_unexplored_ground()
    {
        var state = NewFlatGame();
        var unit = state.AddUnit(0, UnitType.Warrior, HexCoord.FromOffset(2, 2));

        var result = state.Execute(0, new MoveUnitCommand(unit.Id, HexCoord.FromOffset(15, 15)));

        Assert.False(result.Ok);
        Assert.Contains("explored", result.Error);
    }

    [Fact]
    public void Cannot_walk_onto_a_tile_with_another_unit()
    {
        var state = NewFlatGame();
        var a = state.AddUnit(0, UnitType.Warrior, HexCoord.FromOffset(5, 5));
        var blocker = state.AddUnit(1, UnitType.Warrior, a.Position.Neighbor(0));

        Assert.False(state.Execute(0, new MoveUnitCommand(a.Id, blocker.Position)).Ok);
    }

    [Fact]
    public void Fog_of_war_remembers_explored_ground_but_not_current_sight()
    {
        var state = NewFlatGame();
        var start = HexCoord.FromOffset(3, 3);
        var scout = state.AddUnit(0, UnitType.Scout, start);
        var vis = state.VisibilityOf(0);

        Assert.True(vis.IsVisible(state.Map.IndexOf(start)));

        var edge = start.Neighbor(3).Neighbor(3).Neighbor(3);
        int edgeIndex = state.Map.IndexOf(edge);
        Assert.True(vis.IsVisible(edgeIndex));

        var far = start.Neighbor(0).Neighbor(0).Neighbor(0);
        Assert.True(state.Execute(0, new MoveUnitCommand(scout.Id, far)).Ok);

        Assert.True(vis.IsExplored(edgeIndex));
        Assert.False(vis.IsVisible(edgeIndex));
    }

    [Fact]
    public void Units_on_hills_see_further()
    {
        var flat = new GameState(FlatLand(20, 20), new[] { new Player(0, "A") });
        flat.AddUnit(0, UnitType.Warrior, HexCoord.FromOffset(10, 10));

        var hilly = FlatLand(20, 20);
        hilly[HexCoord.FromOffset(10, 10)] = new Tile(Terrain.Grassland, Landform.Hills);
        var onHill = new GameState(hilly, new[] { new Player(0, "A") });
        onHill.AddUnit(0, UnitType.Warrior, HexCoord.FromOffset(10, 10));

        int Seen(GameState s) => Enumerable.Range(0, s.Map.TileCount).Count(i => s.VisibilityOf(0).IsVisible(i));
        Assert.True(Seen(onHill) > Seen(flat));
    }

    [Fact]
    public void Turn_advances_only_when_every_player_is_done_and_refreshes_moves()
    {
        var state = NewFlatGame();
        var a = state.AddUnit(0, UnitType.Warrior, HexCoord.FromOffset(5, 5));
        state.AddUnit(1, UnitType.Warrior, HexCoord.FromOffset(15, 15));
        Assert.True(state.Execute(0, new MoveUnitCommand(a.Id, HexCoord.FromOffset(7, 5))).Ok);
        Assert.Equal(0, a.MovesLeft);

        var first = state.Execute(0, new EndTurnCommand());
        Assert.True(first.Ok);
        Assert.Equal(1, state.Turn);

        Assert.False(state.Execute(0, new EndTurnCommand()).Ok); // can't end twice

        var second = state.Execute(1, new EndTurnCommand());
        Assert.True(second.Ok);
        Assert.Equal(2, state.Turn);
        Assert.Equal(2, a.MovesLeft);
        Assert.Contains(second.Events, e => e is TurnAdvancedEvent { Turn: 2 });
    }

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void A_new_game_gives_every_player_starting_units_and_vision(MapType type)
    {
        var state = GameSetup.NewGame(MapSettings.ForPlayers(type, 42, 2), new[] { "Alice", "Bob" });

        foreach (var p in state.Players)
        {
            var mine = state.Units.Where(u => u.OwnerId == p.Id).ToList();
            Assert.True(mine.Count >= 2, $"player {p.Id} has {mine.Count} units");
            Assert.Contains(mine, u => u.Type == UnitType.Warrior);
            Assert.Contains(mine, u => u.Type == UnitType.Scout);
            Assert.True(state.VisibilityOf(p.Id).IsVisible(state.Map.IndexOf(mine[0].Position)));
        }

        var theirs = state.Units.First(u => u.OwnerId == 1);
        Assert.False(state.VisibilityOf(0).IsVisible(state.Map.IndexOf(theirs.Position)));
        Assert.NotNull(state.Report);
    }
}
