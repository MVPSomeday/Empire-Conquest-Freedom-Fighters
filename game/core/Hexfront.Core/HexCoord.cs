namespace Hexfront.Core;

/// <summary>
/// A hex tile address in axial coordinates (pointy-top layout, r grows toward the south).
/// All game rules use this type; nothing in here knows about 3D.
/// </summary>
public readonly record struct HexCoord(int Q, int R)
{
    /// <summary>Neighbor offsets in order: E, NE, NW, W, SW, SE.</summary>
    public static readonly HexCoord[] Directions =
    {
        new(1, 0), new(1, -1), new(0, -1), new(-1, 0), new(-1, 1), new(0, 1),
    };

    public int S => -Q - R;

    public static HexCoord operator +(HexCoord a, HexCoord b) => new(a.Q + b.Q, a.R + b.R);
    public static HexCoord operator -(HexCoord a, HexCoord b) => new(a.Q - b.Q, a.R - b.R);

    public HexCoord Neighbor(int direction) => this + Directions[direction];

    public IEnumerable<HexCoord> Neighbors()
    {
        for (int i = 0; i < 6; i++) yield return this + Directions[i];
    }

    public int DistanceTo(HexCoord other)
    {
        int dq = Math.Abs(Q - other.Q);
        int dr = Math.Abs(R - other.R);
        int ds = Math.Abs(S - other.S);
        return (dq + dr + ds) / 2;
    }

    /// <summary>Every hex within <paramref name="radius"/> steps, including this one.</summary>
    public IEnumerable<HexCoord> Range(int radius)
    {
        for (int dq = -radius; dq <= radius; dq++)
        {
            int rMin = Math.Max(-radius, -dq - radius);
            int rMax = Math.Min(radius, -dq + radius);
            for (int dr = rMin; dr <= rMax; dr++)
                yield return new HexCoord(Q + dq, R + dr);
        }
    }

    // Rectangular maps are stored in "odd-r" offset coordinates (col, row).

    public static HexCoord FromOffset(int col, int row) => new(col - (row - (row & 1)) / 2, row);

    public (int Col, int Row) ToOffset() => (Q + (R - (R & 1)) / 2, R);

    public override string ToString() => $"({Q},{R})";
}
