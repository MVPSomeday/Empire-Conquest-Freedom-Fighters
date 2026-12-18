namespace Hexfront.Core;

// The terrain model follows Civilization VI: a base terrain, a landform on top of it (flat, hills or
// mountains), and an optional feature (forest, jungle, ...). Yield numbers below are an approximation
// of Civ 6's and live in one table so they're easy to tune.

/// <summary>The base terrain of a tile. Hills and mountains are a <see cref="Landform"/>, not a terrain.</summary>
public enum Terrain : byte
{
    Grassland,
    Plains,
    Desert,
    Tundra,
    Snow,
    Coast,
    Ocean,
    Lake,
}

public enum Landform : byte
{
    Flat,
    Hills,
    Mountains,
}

public enum Feature : byte
{
    None,
    Forest,
    Jungle,
    Marsh,
    Oasis,
    Reef,
    Ice,
}

public enum UnitDomain : byte
{
    Land,
    Sea,
}

/// <summary>One map tile. Height is a small integer level the 3D client turns into elevation.</summary>
public struct Tile
{
    public Terrain Terrain;
    public Landform Landform;
    public Feature Feature;
    public byte Height;

    public Tile(Terrain terrain, Landform landform = Landform.Flat, Feature feature = Feature.None)
    {
        Terrain = terrain;
        Landform = landform;
        Feature = feature;
        Height = HeightFor(terrain, landform);
    }

    public readonly bool IsWater => Terrain is Terrain.Coast or Terrain.Ocean or Terrain.Lake;
    public readonly bool IsLand => !IsWater;

    private static byte HeightFor(Terrain terrain, Landform landform)
    {
        if (terrain == Terrain.Ocean) return 0;
        if (terrain is Terrain.Coast or Terrain.Lake) return 1;
        return landform switch
        {
            Landform.Hills => 4,
            Landform.Mountains => 6,
            _ => 2,
        };
    }
}

public static class TerrainInfo
{
    /// <summary>Returned by <see cref="MoveCost"/> when a domain can't enter the tile at all.</summary>
    public const int Impassable = -1;

    public static int MoveCost(Tile t, UnitDomain domain)
    {
        if (domain == UnitDomain.Sea)
            return t.IsWater && t.Feature != Feature.Ice ? 1 : Impassable;

        if (t.IsWater || t.Landform == Landform.Mountains) return Impassable;

        int cost = t.Landform == Landform.Hills ? 2 : 1;
        if (t.Feature is Feature.Forest or Feature.Jungle or Feature.Marsh) cost = Math.Max(cost, 2);
        return cost;
    }

    /// <summary>Extra sight range for a unit standing on high ground.</summary>
    public static int VisionBonus(Tile t) => t.Landform switch
    {
        Landform.Hills => 1,
        Landform.Mountains => 2,
        _ => 0,
    };

    /// <summary>Food and production a tile gives (approximating Civ 6; tune here).</summary>
    public static (int Food, int Production) Yield(Tile t)
    {
        if (t.IsWater)
        {
            return t.Feature switch
            {
                Feature.Ice => (0, 0),
                Feature.Reef => (1, 1),
                _ => t.Terrain == Terrain.Lake ? (2, 0) : (1, 0),
            };
        }

        if (t.Landform == Landform.Mountains) return (0, 0);
        if (t.Feature == Feature.Oasis) return (3, 0);

        var (food, prod) = t.Terrain switch
        {
            Terrain.Grassland => (2, 0),
            Terrain.Plains => (1, 1),
            Terrain.Tundra => (1, 0),
            _ => (0, 0), // desert, snow
        };

        if (t.Landform == Landform.Hills) prod += 1;
        switch (t.Feature)
        {
            case Feature.Forest: prod += 1; break;
            case Feature.Jungle: food += 1; break;
            case Feature.Marsh: food += 1; break;
        }
        return (food, prod);
    }

    public static string DisplayName(Tile t)
    {
        if (t.IsWater)
        {
            string water = t.Terrain == Terrain.Ocean ? "Ocean" : t.Terrain.ToString();
            return t.Feature is Feature.Reef or Feature.Ice ? $"{water} with {t.Feature}" : water;
        }

        if (t.Landform == Landform.Mountains) return "Mountains";
        if (t.Feature == Feature.Oasis) return "Oasis";

        string name = t.Terrain.ToString();
        if (t.Landform == Landform.Hills) name += " Hills";
        if (t.Feature != Feature.None) name += $" with {t.Feature}";
        return name;
    }
}
