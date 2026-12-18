namespace Hexfront.Core;

public enum MapType
{
    /// <summary>One big landmass.</summary>
    Pangaea,
    /// <summary>A few large continents plus some small islands.</summary>
    Continents,
    /// <summary>Lots of small islands.</summary>
    Archipelago,
    /// <summary>A ring of land around a large inner sea.</summary>
    InlandSea,
}

public sealed record MapSettings(MapType Type, int Width, int Height, int Seed, int PlayerCount)
{
    /// <summary>A sensible map size for the number of players (a bit smaller than Civ 6's standard sizes).</summary>
    public static MapSettings ForPlayers(MapType type, int seed, int playerCount)
    {
        var (w, h) = playerCount switch
        {
            <= 2 => (48, 30),
            <= 4 => (66, 42),
            <= 6 => (84, 54),
            _ => (96, 60),
        };
        return new MapSettings(type, w, h, seed, playerCount);
    }
}
