using Hexfront.Core;
using Xunit;
using Xunit.Abstractions;

namespace Hexfront.Core.Tests;

public class MapAndGameTests
{
    private readonly ITestOutputHelper _output;

    public MapAndGameTests(ITestOutputHelper output) => _output = output;

    private static string[] TwoPlayers => new[] { "Alice", "Bob" };

    [Fact]
    public void Same_seed_gives_identical_maps()
    {
        var a = MapGenerator.Generate(42, 60, 40, 2);
        var b = MapGenerator.Generate(42, 60, 40, 2);

        for (int i = 0; i < a.Map.TileCount; i++)
        {
            Assert.Equal(a.Map.GetByIndex(i).Terrain, b.Map.GetByIndex(i).Terrain);
            Assert.Equal(a.Map.GetByIndex(i).Height, b.Map.GetByIndex(i).Height);
        }
        Assert.Equal(a.StartPositions, b.StartPositions);
    }

    [Fact]
    public void Different_seeds_give_different_maps()
    {
        var a = MapGenerator.Generate(1, 60, 40, 2).Map;
        var b = MapGenerator.Generate(2, 60, 40, 2).Map;
        int differences = Enumerable.Range(0, a.TileCount)
            .Count(i => a.GetByIndex(i).Terrain != b.GetByIndex(i).Terrain);
        Assert.True(differences > a.TileCount / 10);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(42)]
    [InlineData(1234)]
    [InlineData(99999)]
    public void Maps_have_a_sensible_mix_of_land_and_sea(int seed)
    {
        var map = MapGenerator.Generate(seed, 80, 50, 4).Map;
        double land = Enumerable.Range(0, map.TileCount)
            .Count(i => !TerrainInfo.IsWater(map.GetByIndex(i).Terrain)) / (double)map.TileCount;
        _output.WriteLine($"seed {seed}: {land:P0} land");

        Assert.InRange(land, 0.20, 0.65);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(42)]
    [InlineData(2024)]
    public void Starting_positions_are_walkable_and_spread_apart(int seed)
    {
        var gen = MapGenerator.Generate(seed, 80, 50, 4);
        Assert.Equal(4, gen.StartPositions.Count);

        foreach (var s in gen.StartPositions)
            Assert.True(TerrainInfo.MoveCost(gen.Map[s].Terrain, UnitDomain.Land) > 0);

        for (int i = 0; i < 4; i++)
        for (int j = i + 1; j < 4; j++)
            Assert.True(gen.StartPositions[i].DistanceTo(gen.StartPositions[j]) >= 8,
                $"starts {i} and {j} are too close");
    }

    [Fact]
    public void Print_a_sample_map_for_eyeballing()
    {
        var gen = MapGenerator.Generate(42, 70, 34, 2);
        for (int row = 0; row < gen.Map.Height; row++)
        {
            var line = new char[gen.Map.Width + (row % 2)];
            Array.Fill(line, ' ');
            for (int col = 0; col < gen.Map.Width; col++)
            {
                var h = HexCoord.FromOffset(col, row);
                line[col + (row % 2)] = gen.Map[h].Terrain switch
                {
                    Terrain.DeepOcean => '~',
                    Terrain.Coast => '-',
                    Terrain.Grassland => '"',
                    Terrain.Plains => '.',
                    Terrain.Desert => ':',
                    Terrain.Forest => 'f',
                    Terrain.Hills => 'n',
                    Terrain.Mountains => 'M',
                    _ => '?',
                };
            }
            _output.WriteLine(new string(line));
        }
    }

    // ---- Pathfinding -------------------------------------------------------

    private static GameMap FlatLand(int w, int h, Terrain t = Terrain.Grassland)
    {
        var map = new GameMap(w, h);
        foreach (var c in map.AllCoords()) map[c] = new Tile(t, 2);
        return map;
    }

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
        // A wall of mountains in between, with a gap at the top.
        for (int row = 1; row < 10; row++) map[HexCoord.FromOffset(4, row)] = new Tile(Terrain.Mountains, 5);

        var path = Pathfinder.FindPath(map, UnitDomain.Land, start, goal, _ => false);

        Assert.NotNull(path);
        Assert.All(path!, h => Assert.NotEqual(Terrain.Mountains, map[h].Terrain));
        Assert.True(path.Count > start.DistanceTo(goal));
    }

    [Fact]
    public void No_path_when_the_goal_is_walled_off()
    {
        var map = FlatLand(10, 10);
        for (int row = 0; row < 10; row++) map[HexCoord.FromOffset(4, row)] = new Tile(Terrain.Mountains, 5);
        for (int row = 0; row < 10; row++) map[HexCoord.FromOffset(5, row)] = new Tile(Terrain.Mountains, 5);

        var path = Pathfinder.FindPath(map, UnitDomain.Land, HexCoord.FromOffset(1, 5), HexCoord.FromOffset(8, 5), _ => false);
        Assert.Null(path);
    }

    [Fact]
    public void Ships_stay_on_water_and_walkers_stay_off_it()
    {
        var map = FlatLand(10, 10);
        foreach (var c in map.AllCoords())
            if (c.ToOffset().Col is 4 or 5) map[c] = new Tile(Terrain.Coast, 1);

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
        // Surround the start's east neighbor with hills (cost 2).
        var east = start.Neighbor(0);
        map[east] = new Tile(Terrain.Hills, 3);

        var reach = Pathfinder.ReachableThisTurn(map, UnitDomain.Land, start, 2, _ => false);

        Assert.Equal(2, reach[east]); // hills eat both move points
        Assert.DoesNotContain(start, reach.Keys);
        Assert.True(reach.Keys.All(h => h.DistanceTo(start) <= 2));
        // Beyond the hills is only reachable by going around: east+1 costs 2 + 1, too much.
        Assert.DoesNotContain(east.Neighbor(0), reach.Keys);
    }

    // ---- Game rules --------------------------------------------------------

    private static GameState NewFlatGame()
    {
        var map = FlatLand(20, 20);
        var state = new GameState(map, new[] { new Player(0, "A"), new Player(1, "B") });
        return state;
    }

    [Fact]
    public void A_unit_moves_and_spends_move_points()
    {
        var state = NewFlatGame();
        var start = HexCoord.FromOffset(5, 5);
        var unit = state.AddUnit(0, UnitType.Warrior, start); // 2 moves
        var target = start.Neighbor(0).Neighbor(0);
        // Explore the tile first (units start seeing radius 2, so it's already visible).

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
        // Reveal the destination by placing a second unit that can see it.
        var target = HexCoord.FromOffset(12, 5);
        state.AddUnit(0, UnitType.Scout, HexCoord.FromOffset(11, 5));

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

        var result = state.Execute(0, new MoveUnitCommand(enemy.Id, HexCoord.FromOffset(5, 6)));

        Assert.False(result.Ok);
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

        var result = state.Execute(0, new MoveUnitCommand(a.Id, blocker.Position));

        Assert.False(result.Ok);
    }

    [Fact]
    public void Fog_of_war_remembers_explored_ground_but_not_current_sight()
    {
        var state = NewFlatGame();
        var start = HexCoord.FromOffset(3, 3);
        var scout = state.AddUnit(0, UnitType.Scout, start);
        var vis = state.VisibilityOf(0);

        int startIndex = state.Map.IndexOf(start);
        Assert.True(vis.IsVisible(startIndex));

        // A tile at the edge of sight now; after walking away it is explored but no longer visible.
        var edge = start.Neighbor(3).Neighbor(3).Neighbor(3);
        int edgeIndex = state.Map.IndexOf(edge);
        Assert.True(vis.IsVisible(edgeIndex));

        var far = start.Neighbor(0).Neighbor(0).Neighbor(0);
        Assert.True(state.Execute(0, new MoveUnitCommand(scout.Id, far)).Ok);

        Assert.True(vis.IsExplored(edgeIndex));
        Assert.False(vis.IsVisible(edgeIndex));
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

    [Fact]
    public void A_new_game_gives_every_player_starting_units_and_vision()
    {
        var state = GameSetup.NewGame(42, 80, 50, TwoPlayers);

        foreach (var p in state.Players)
        {
            var mine = state.Units.Where(u => u.OwnerId == p.Id).ToList();
            Assert.True(mine.Count >= 2, $"player {p.Id} has {mine.Count} units");
            Assert.Contains(mine, u => u.Type == UnitType.Warrior);
            Assert.Contains(mine, u => u.Type == UnitType.Scout);
            Assert.True(state.VisibilityOf(p.Id).IsVisible(state.Map.IndexOf(mine[0].Position)));
        }

        // Nobody can see the other player at the start.
        var theirs = state.Units.First(u => u.OwnerId == 1);
        Assert.False(state.VisibilityOf(0).IsVisible(state.Map.IndexOf(theirs.Position)));
    }
}
