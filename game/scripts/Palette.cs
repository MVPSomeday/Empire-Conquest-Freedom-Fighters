using Godot;
using Hexfront.Core;

namespace Hexfront;

/// <summary>Placeholder colors. Real art replaces these later.</summary>
public static class Palette
{
    public static Color TerrainColor(Terrain t) => t switch
    {
        Terrain.DeepOcean => new Color(0.05f, 0.16f, 0.36f),
        Terrain.Coast => new Color(0.13f, 0.42f, 0.62f),
        Terrain.Grassland => new Color(0.30f, 0.62f, 0.22f),
        Terrain.Plains => new Color(0.62f, 0.68f, 0.30f),
        Terrain.Desert => new Color(0.86f, 0.76f, 0.46f),
        Terrain.Forest => new Color(0.20f, 0.50f, 0.22f),
        Terrain.Hills => new Color(0.52f, 0.50f, 0.28f),
        Terrain.Mountains => new Color(0.46f, 0.44f, 0.42f),
        _ => Colors.Magenta,
    };

    public static readonly Color[] PlayerColors =
    {
        new(0.86f, 0.18f, 0.18f), // red
        new(0.20f, 0.42f, 0.92f), // blue
        new(0.95f, 0.78f, 0.15f), // yellow
        new(0.62f, 0.25f, 0.82f), // purple
        new(0.95f, 0.50f, 0.12f), // orange
        new(0.15f, 0.75f, 0.70f), // teal
        new(0.92f, 0.45f, 0.70f), // pink
        new(0.85f, 0.85f, 0.85f), // white
    };

    public static Color ForPlayer(int playerId) => PlayerColors[playerId % PlayerColors.Length];
}
