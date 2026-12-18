namespace Hexfront.Core;

public enum UnitType : byte
{
    Scout,
    Warrior,
    Galley,
}

public readonly record struct UnitStats(UnitDomain Domain, int MaxMoves, int Vision, string Name);

public static class UnitCatalog
{
    public static UnitStats Get(UnitType type) => type switch
    {
        UnitType.Scout => new(UnitDomain.Land, 3, 3, "Scout"),
        UnitType.Warrior => new(UnitDomain.Land, 2, 2, "Warrior"),
        UnitType.Galley => new(UnitDomain.Sea, 4, 3, "Galley"),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };
}

public sealed class Unit
{
    public int Id { get; }
    public int OwnerId { get; }
    public UnitType Type { get; }
    public HexCoord Position { get; set; }
    public int MovesLeft { get; set; }

    /// <summary>A standing "go to" order. Followed automatically each turn until reached or blocked.</summary>
    public HexCoord? Destination { get; set; }

    public UnitStats Stats => UnitCatalog.Get(Type);

    public Unit(int id, int ownerId, UnitType type, HexCoord position)
    {
        Id = id;
        OwnerId = ownerId;
        Type = type;
        Position = position;
        MovesLeft = Stats.MaxMoves;
    }
}

public sealed class Player
{
    public int Id { get; }
    public string Name { get; }
    public bool Ready { get; set; }

    public Player(int id, string name)
    {
        Id = id;
        Name = name;
    }
}
