using Godot;
using Hexfront.Core;

namespace Hexfront;

/// <summary>Placeholder colors. Real art replaces these later.</summary>
public static class Palette
{
    public static Color BaseColor(Terrain t) => t switch
    {
        Terrain.Grassland => new Color(0.30f, 0.62f, 0.22f),
        Terrain.Plains => new Color(0.64f, 0.68f, 0.30f),
        Terrain.Desert => new Color(0.86f, 0.76f, 0.46f),
        Terrain.Tundra => new Color(0.58f, 0.62f, 0.55f),
        Terrain.Snow => new Color(0.93f, 0.96f, 1.00f),
        Terrain.Coast => new Color(0.13f, 0.45f, 0.66f),
        Terrain.Ocean => new Color(0.05f, 0.17f, 0.40f),
        Terrain.Lake => new Color(0.20f, 0.58f, 0.80f),
        _ => Colors.Magenta,
    };

    /// <summary>The color of a tile's ground, with its landform and feature mixed in.</summary>
    public static Color TileColor(Tile t)
    {
        var c = BaseColor(t.Terrain);

        if (t.IsWater)
        {
            if (t.Feature == Feature.Reef) c = c.Lerp(new Color(0.15f, 0.62f, 0.62f), 0.55f);
            return c;
        }

        if (t.Landform == Landform.Mountains) return c.Lerp(new Color(0.45f, 0.43f, 0.42f), 0.8f);
        if (t.Landform == Landform.Hills) c = c.Darkened(0.14f);

        return t.Feature switch
        {
            Feature.Forest => c.Lerp(new Color(0.13f, 0.38f, 0.17f), 0.30f),
            Feature.Jungle => c.Lerp(new Color(0.05f, 0.34f, 0.14f), 0.55f),
            Feature.Marsh => c.Lerp(new Color(0.22f, 0.40f, 0.38f), 0.65f),
            Feature.Oasis => c.Lerp(new Color(0.40f, 0.72f, 0.45f), 0.35f),
            _ => c,
        };
    }

    public static readonly string[] PlayerNames =
    {
        "Red", "Blue", "Yellow", "Purple", "Orange", "Teal", "Pink", "White",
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
