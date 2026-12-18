namespace Hexfront.Core;

public static class GameSetup
{
    /// <summary>Creates a fresh game: generates the map, places each player's starting units.</summary>
    public static GameState NewGame(MapSettings settings, IReadOnlyList<string> playerNames)
    {
        var generated = MapGenerator.Generate(settings with { PlayerCount = playerNames.Count });
        var players = playerNames.Select((name, i) => new Player(i, name)).ToList();
        var state = new GameState(generated.Map, players) { Report = generated.Report };

        for (int i = 0; i < players.Count && i < generated.StartPositions.Count; i++)
            PlaceStartingUnits(state, i, generated.StartPositions[i]);

        for (int i = 0; i < players.Count; i++) state.RecomputeVisibility(i);
        return state;
    }

    private static void PlaceStartingUnits(GameState state, int playerId, HexCoord start)
    {
        var landSpots = start.Range(2)
            .Where(h => state.Map.Contains(h)
                        && TerrainInfo.MoveCost(state.Map[h], UnitDomain.Land) != TerrainInfo.Impassable
                        && state.UnitAt(h) is null)
            .OrderBy(h => h.DistanceTo(start))
            .ThenBy(h => h.R)
            .ThenBy(h => h.Q)
            .ToList();

        if (landSpots.Count > 0) state.AddUnit(playerId, UnitType.Warrior, landSpots[0]);
        if (landSpots.Count > 1) state.AddUnit(playerId, UnitType.Scout, landSpots[1]);

        // A boat, if there's open water near the start.
        var seaSpot = start.Range(5)
            .Where(h => state.Map.Contains(h)
                        && state.Map[h].Terrain == Terrain.Coast
                        && state.Map[h].Feature == Feature.None
                        && state.UnitAt(h) is null)
            .OrderBy(h => h.DistanceTo(start))
            .ThenBy(h => h.R)
            .ThenBy(h => h.Q)
            .Cast<HexCoord?>()
            .FirstOrDefault();

        if (seaSpot is { } spot) state.AddUnit(playerId, UnitType.Galley, spot);
    }
}
