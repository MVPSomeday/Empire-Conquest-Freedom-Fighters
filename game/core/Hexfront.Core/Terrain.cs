namespace Hexfront.Core;

public enum Terrain : byte
{
    DeepOcean,
    Coast,
    Grassland,
    Plains,
    Desert,
    Forest,
    Hills,
    Mountains,
}

public enum UnitDomain : byte
{
    Land,
    Sea,
}

public static class TerrainInfo
{
    /// <summary>Returned by <see cref="MoveCost"/> when a domain can't enter the terrain at all.</summary>
    public const int Impassable = -1;

    public static bool IsWater(Terrain t) => t is Terrain.DeepOcean or Terrain.Coast;

    public static int MoveCost(Terrain t, UnitDomain domain)
    {
        if (domain == UnitDomain.Sea)
            return IsWater(t) ? 1 : Impassable;

        return t switch
        {
            Terrain.Grassland or Terrain.Plains or Terrain.Desert => 1,
            Terrain.Forest or Terrain.Hills => 2,
            _ => Impassable, // water and mountains
        };
    }

    /// <summary>Extra sight range for a unit standing on high ground.</summary>
    public static int VisionBonus(Terrain t) => t switch
    {
        Terrain.Hills => 1,
        Terrain.Mountains => 2,
        _ => 0,
    };

    public static string DisplayName(Terrain t) => t switch
    {
        Terrain.DeepOcean => "Deep Ocean",
        Terrain.Coast => "Coast",
        Terrain.Grassland => "Grassland",
        Terrain.Plains => "Plains",
        Terrain.Desert => "Desert",
        Terrain.Forest => "Forest",
        Terrain.Hills => "Hills",
        Terrain.Mountains => "Mountains",
        _ => t.ToString(),
    };
}
