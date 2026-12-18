namespace Hexfront.Core;

public static class Pathfinder
{
    /// <summary>
    /// Cheapest route from <paramref name="start"/> to <paramref name="goal"/> (A*). The result excludes the
    /// start and includes the goal; null if there's no route. Tiles for which <paramref name="isBlocked"/> is
    /// true can't be entered (the goal included).
    /// </summary>
    public static List<HexCoord>? FindPath(
        GameMap map, UnitDomain domain, HexCoord start, HexCoord goal, Func<HexCoord, bool> isBlocked)
    {
        if (!map.Contains(start) || !map.Contains(goal) || start == goal) return null;
        if (!CanEnter(map, domain, goal, isBlocked)) return null;

        var cost = new Dictionary<HexCoord, int> { [start] = 0 };
        var cameFrom = new Dictionary<HexCoord, HexCoord>();
        var open = new PriorityQueue<HexCoord, (int Priority, int Sequence)>();
        int sequence = 0; // makes ties resolve the same way every time
        open.Enqueue(start, (start.DistanceTo(goal), sequence++));

        while (open.TryDequeue(out var current, out _))
        {
            if (current == goal) return Rebuild(cameFrom, start, goal);

            foreach (var next in map.NeighborsOf(current))
            {
                if (!CanEnter(map, domain, next, isBlocked)) continue;

                int step = TerrainInfo.MoveCost(map[next].Terrain, domain);
                int newCost = cost[current] + step;
                if (cost.TryGetValue(next, out int known) && known <= newCost) continue;

                cost[next] = newCost;
                cameFrom[next] = current;
                open.Enqueue(next, (newCost + next.DistanceTo(goal), sequence++));
            }
        }

        return null;
    }

    /// <summary>
    /// Every tile a unit can reach with its remaining moves this turn, with the move points it would spend.
    /// A unit with any moves left may always enter the next tile, spending whatever it has left.
    /// </summary>
    public static Dictionary<HexCoord, int> ReachableThisTurn(
        GameMap map, UnitDomain domain, HexCoord start, int movesLeft, Func<HexCoord, bool> isBlocked)
    {
        var spent = new Dictionary<HexCoord, int> { [start] = 0 };
        var open = new PriorityQueue<HexCoord, (int Priority, int Sequence)>();
        int sequence = 0;
        open.Enqueue(start, (0, sequence++));

        while (open.TryDequeue(out var current, out _))
        {
            int currentSpent = spent[current];
            if (currentSpent >= movesLeft) continue; // nothing left to move with

            foreach (var next in map.NeighborsOf(current))
            {
                if (!CanEnter(map, domain, next, isBlocked)) continue;

                int step = TerrainInfo.MoveCost(map[next].Terrain, domain);
                int newSpent = Math.Min(movesLeft, currentSpent + step);
                if (spent.TryGetValue(next, out int known) && known <= newSpent) continue;

                spent[next] = newSpent;
                open.Enqueue(next, (newSpent, sequence++));
            }
        }

        spent.Remove(start);
        return spent;
    }

    private static bool CanEnter(GameMap map, UnitDomain domain, HexCoord h, Func<HexCoord, bool> isBlocked) =>
        map.Contains(h)
        && TerrainInfo.MoveCost(map[h].Terrain, domain) != TerrainInfo.Impassable
        && !isBlocked(h);

    private static List<HexCoord> Rebuild(Dictionary<HexCoord, HexCoord> cameFrom, HexCoord start, HexCoord goal)
    {
        var path = new List<HexCoord>();
        for (var at = goal; at != start; at = cameFrom[at]) path.Add(at);
        path.Reverse();
        return path;
    }
}
