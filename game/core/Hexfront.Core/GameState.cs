namespace Hexfront.Core;

/// <summary>
/// The authoritative state of one game. All changes go through <see cref="Execute"/>, which validates the
/// command against the rules. Nothing here touches graphics or the network.
/// </summary>
public sealed class GameState
{
    private readonly SortedDictionary<int, Unit> _units = new();
    private readonly PlayerVisibility[] _visibility;
    private int _nextUnitId = 1;

    public GameMap Map { get; }
    public IReadOnlyList<Player> Players { get; }
    public int Turn { get; private set; } = 1;

    /// <summary>How the map turned out (fairness numbers). Null for hand-built test maps.</summary>
    public MapReport? Report { get; init; }

    public IEnumerable<Unit> Units => _units.Values;

    public GameState(GameMap map, IReadOnlyList<Player> players)
    {
        Map = map;
        Players = players;
        _visibility = players.Select(_ => new PlayerVisibility(map.TileCount)).ToArray();
    }

    public PlayerVisibility VisibilityOf(int playerId) => _visibility[playerId];

    public Unit? GetUnit(int id) => _units.TryGetValue(id, out var u) ? u : null;

    public Unit? UnitAt(HexCoord h) => _units.Values.FirstOrDefault(u => u.Position == h);

    public Unit AddUnit(int ownerId, UnitType type, HexCoord position)
    {
        var unit = new Unit(_nextUnitId++, ownerId, type, position);
        _units.Add(unit.Id, unit);
        RecomputeVisibility(ownerId);
        return unit;
    }

    // ---- Queries the client can use for planning previews -------------------

    private bool IsOccupied(HexCoord h) => UnitAt(h) is not null;

    /// <summary>Where this unit can get to with its remaining moves this turn (tile -> move points spent).</summary>
    public Dictionary<HexCoord, int> ReachableTiles(Unit unit) =>
        Pathfinder.ReachableThisTurn(Map, unit.Stats.Domain, unit.Position, unit.MovesLeft, IsOccupied);

    /// <summary>The full route to a tile, possibly taking several turns.</summary>
    public List<HexCoord>? PathTo(Unit unit, HexCoord target) =>
        Pathfinder.FindPath(Map, unit.Stats.Domain, unit.Position, target, IsOccupied);

    /// <summary>
    /// A fingerprint of everything that matters in the state. Two machines that replayed the same commands must
    /// get the same number; if they don't, they have drifted apart ("desync").
    /// </summary>
    public uint Checksum()
    {
        unchecked
        {
            uint h = 2166136261;
            void Mix(int v) { h = (h ^ (uint)v) * 16777619; }

            Mix(Turn);
            foreach (var p in Players) Mix(p.Ready ? 1 : 0);
            foreach (var u in _units.Values)
            {
                Mix(u.Id); Mix(u.OwnerId); Mix((int)u.Type);
                Mix(u.Position.Q); Mix(u.Position.R); Mix(u.MovesLeft);
                Mix(u.Destination?.Q ?? int.MinValue); Mix(u.Destination?.R ?? int.MinValue);
            }
            return h;
        }
    }

    // ---- Commands ----------------------------------------------------------

    public CommandResult Execute(int playerId, GameCommand command)
    {
        if (playerId < 0 || playerId >= Players.Count) return CommandResult.Fail("Unknown player.");

        return command switch
        {
            MoveUnitCommand move => HandleMove(playerId, move),
            EndTurnCommand => HandleEndTurn(playerId),
            _ => CommandResult.Fail("Unknown command."),
        };
    }

    private CommandResult HandleMove(int playerId, MoveUnitCommand cmd)
    {
        var unit = GetUnit(cmd.UnitId);
        if (unit is null) return CommandResult.Fail("That unit doesn't exist.");
        if (unit.OwnerId != playerId) return CommandResult.Fail("That isn't your unit.");
        if (!Map.Contains(cmd.Target)) return CommandResult.Fail("That tile is off the map.");
        if (cmd.Target == unit.Position) return CommandResult.Fail("The unit is already there.");

        // Players can only order moves to ground they have actually seen.
        if (!VisibilityOf(playerId).IsExplored(Map.IndexOf(cmd.Target)))
            return CommandResult.Fail("You haven't explored that tile.");

        if (TerrainInfo.MoveCost(Map[cmd.Target], unit.Stats.Domain) == TerrainInfo.Impassable)
            return CommandResult.Fail($"A {unit.Stats.Name} can't enter {TerrainInfo.DisplayName(Map[cmd.Target])}.");
        if (IsOccupied(cmd.Target)) return CommandResult.Fail("Another unit is on that tile.");
        if (PathTo(unit, cmd.Target) is null) return CommandResult.Fail("There's no route there.");

        unit.Destination = cmd.Target;
        var events = new List<GameEvent>();
        FollowOrder(unit, events);
        return CommandResult.Success(events);
    }

    private CommandResult HandleEndTurn(int playerId)
    {
        var events = new List<GameEvent>();
        var player = Players[playerId];
        if (player.Ready) return CommandResult.Fail("You've already ended your turn.");

        player.Ready = true;
        events.Add(new PlayerReadyEvent(playerId));

        if (Players.All(p => p.Ready)) AdvanceTurn(events);
        return CommandResult.Success(events);
    }

    // ---- Turn flow ---------------------------------------------------------

    private void AdvanceTurn(List<GameEvent> events)
    {
        Turn++;
        foreach (var p in Players) p.Ready = false;
        foreach (var unit in _units.Values) unit.MovesLeft = unit.Stats.MaxMoves;

        // Units with standing orders carry on automatically.
        foreach (var unit in _units.Values.ToList()) FollowOrder(unit, events);

        for (int i = 0; i < Players.Count; i++) RecomputeVisibility(i);
        events.Add(new TurnAdvancedEvent(Turn));
    }

    /// <summary>Moves a unit along its standing order as far as its movement allows.</summary>
    private void FollowOrder(Unit unit, List<GameEvent> events)
    {
        if (unit.Destination is not { } destination) return;

        var path = unit.Position == destination ? null : PathTo(unit, destination);
        if (path is null)
        {
            unit.Destination = null; // arrived, or no longer reachable
            return;
        }

        var from = unit.Position;
        var travelled = new List<HexCoord>();
        foreach (var step in path)
        {
            if (unit.MovesLeft <= 0) break;
            int cost = TerrainInfo.MoveCost(Map[step], unit.Stats.Domain);
            unit.MovesLeft = Math.Max(0, unit.MovesLeft - cost);
            unit.Position = step;
            travelled.Add(step);
        }

        if (unit.Position == destination) unit.Destination = null;
        if (travelled.Count == 0) return;

        RecomputeVisibility(unit.OwnerId);
        events.Add(new UnitMovedEvent(unit.Id, unit.OwnerId, from, travelled));
    }

    // ---- Fog of war --------------------------------------------------------

    public void RecomputeVisibility(int playerId)
    {
        var vis = _visibility[playerId];
        vis.ClearVisible();

        foreach (var unit in _units.Values)
        {
            if (unit.OwnerId != playerId) continue;
            int radius = unit.Stats.Vision + TerrainInfo.VisionBonus(Map[unit.Position]);
            foreach (var h in unit.Position.Range(radius))
                if (Map.Contains(h)) vis.Reveal(Map.IndexOf(h));
        }
    }
}
