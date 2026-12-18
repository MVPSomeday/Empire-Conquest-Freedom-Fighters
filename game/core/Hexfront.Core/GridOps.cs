namespace Hexfront.Core;

/// <summary>Index-based graph helpers over a map, used by generation and analysis.</summary>
internal static class GridOps
{
    public static int[][] BuildNeighbors(GameMap map)
    {
        var nb = new int[map.TileCount][];
        for (int i = 0; i < nb.Length; i++)
        {
            var list = new List<int>(6);
            foreach (var n in map.NeighborsOf(map.CoordOf(i))) list.Add(map.IndexOf(n));
            nb[i] = list.ToArray();
        }
        return nb;
    }

    /// <summary>Steps from each tile to the nearest source tile (0 for sources, int.MaxValue if unreachable).</summary>
    public static int[] Distance(int[][] nb, Func<int, bool> isSource)
    {
        var dist = new int[nb.Length];
        var queue = new Queue<int>();
        for (int i = 0; i < nb.Length; i++)
        {
            if (isSource(i)) { dist[i] = 0; queue.Enqueue(i); }
            else dist[i] = int.MaxValue;
        }

        while (queue.Count > 0)
        {
            int cur = queue.Dequeue();
            foreach (int next in nb[cur])
            {
                if (dist[next] != int.MaxValue) continue;
                dist[next] = dist[cur] + 1;
                queue.Enqueue(next);
            }
        }
        return dist;
    }

    /// <summary>Connected groups of tiles satisfying <paramref name="member"/>. Id is -1 for non-members.</summary>
    public static (int[] Id, List<int> Sizes) Components(int[][] nb, Func<int, bool> member)
    {
        var id = new int[nb.Length];
        Array.Fill(id, -1);
        var sizes = new List<int>();

        for (int start = 0; start < nb.Length; start++)
        {
            if (id[start] != -1 || !member(start)) continue;

            int comp = sizes.Count;
            int size = 0;
            var stack = new Stack<int>();
            stack.Push(start);
            id[start] = comp;

            while (stack.Count > 0)
            {
                int cur = stack.Pop();
                size++;
                foreach (int next in nb[cur])
                {
                    if (id[next] != -1 || !member(next)) continue;
                    id[next] = comp;
                    stack.Push(next);
                }
            }
            sizes.Add(size);
        }
        return (id, sizes);
    }
}
