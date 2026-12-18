namespace Hexfront.Core;

/// <summary>One map tile. Height is a small integer level the 3D client turns into elevation.</summary>
public struct Tile
{
    public Terrain Terrain;
    public byte Height;

    public Tile(Terrain terrain, byte height)
    {
        Terrain = terrain;
        Height = height;
    }
}

/// <summary>A rectangular grid of hexes. Hex coordinates are axial; storage is by offset (col, row).</summary>
public sealed class GameMap
{
    private readonly Tile[] _tiles;

    public int Width { get; }
    public int Height { get; }

    public GameMap(int width, int height)
    {
        Width = width;
        Height = height;
        _tiles = new Tile[width * height];
    }

    public int TileCount => _tiles.Length;

    public bool Contains(HexCoord h)
    {
        var (col, row) = h.ToOffset();
        return col >= 0 && col < Width && row >= 0 && row < Height;
    }

    public int IndexOf(HexCoord h)
    {
        var (col, row) = h.ToOffset();
        return row * Width + col;
    }

    public HexCoord CoordOf(int index) => HexCoord.FromOffset(index % Width, index / Width);

    public Tile this[HexCoord h]
    {
        get => _tiles[IndexOf(h)];
        set => _tiles[IndexOf(h)] = value;
    }

    public Tile GetByIndex(int index) => _tiles[index];

    public IEnumerable<HexCoord> AllCoords()
    {
        for (int i = 0; i < _tiles.Length; i++) yield return CoordOf(i);
    }

    public IEnumerable<HexCoord> NeighborsOf(HexCoord h)
    {
        foreach (var n in h.Neighbors())
            if (Contains(n)) yield return n;
    }
}
