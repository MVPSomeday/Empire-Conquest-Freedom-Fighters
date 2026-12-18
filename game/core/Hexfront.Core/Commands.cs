namespace Hexfront.Core;

// Everything a player can do is a command. Clients send commands; the authoritative game state
// validates and applies them, and reports what happened as events. Later these go over the network.

public abstract record GameCommand;

/// <summary>Order a unit to go to a tile. If it's too far for one turn, the unit keeps going on later turns.</summary>
public sealed record MoveUnitCommand(int UnitId, HexCoord Target) : GameCommand;

/// <summary>Say "I'm done this turn". The turn advances when every player is done.</summary>
public sealed record EndTurnCommand : GameCommand;

public abstract record GameEvent;

public sealed record UnitMovedEvent(int UnitId, int OwnerId, HexCoord From, IReadOnlyList<HexCoord> Path) : GameEvent;

public sealed record PlayerReadyEvent(int PlayerId) : GameEvent;

public sealed record TurnAdvancedEvent(int Turn) : GameEvent;

public sealed record CommandResult(bool Ok, string? Error, IReadOnlyList<GameEvent> Events)
{
    public static CommandResult Fail(string error) => new(false, error, Array.Empty<GameEvent>());
    public static CommandResult Success(IReadOnlyList<GameEvent> events) => new(true, null, events);
}
