using System.Globalization;

namespace Hexfront.Core;

// Everything the network layer needs, without any networking in it. The server owns a GameHost and appends
// every accepted command to a log. Clients rebuild the same game from the config and replay the log, so
// everyone ends up in exactly the same state.

/// <summary>What defines a game: with this and the command log, anyone can rebuild it exactly.</summary>
public sealed record GameConfig(MapType MapType, int Seed, int PlayerCount)
{
    public static readonly string[] PlayerNames = { "Red", "Blue", "Yellow", "Purple", "Orange", "Teal", "Pink", "White" };

    public const int MaxPlayers = 8;

    public IReadOnlyList<string> Names => PlayerNames.Take(PlayerCount).ToList();

    public GameState CreateState() =>
        GameSetup.NewGame(MapSettings.ForPlayers(MapType, Seed, PlayerCount), Names);

    public string Encode() => string.Join(',', MapType, Seed.ToString(CultureInfo.InvariantCulture), PlayerCount.ToString(CultureInfo.InvariantCulture));

    public static GameConfig? Decode(string text)
    {
        var parts = text.Split(',');
        if (parts.Length != 3) return null;
        if (!Enum.TryParse(parts[0], out MapType type)) return null;
        if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed)) return null;
        if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int players)) return null;
        if (players < 1 || players > MaxPlayers) return null;
        return new GameConfig(type, seed, players);
    }
}

/// <summary>One accepted command and who issued it.</summary>
public readonly record struct LogEntry(int PlayerId, GameCommand Command);

/// <summary>Commands as short text lines, e.g. "move 14 3 -2" and "end". Easy to send and to read in logs.</summary>
public static class CommandText
{
    public static string Format(GameCommand command) => command switch
    {
        MoveUnitCommand m => $"move {m.UnitId} {m.Target.Q} {m.Target.R}",
        EndTurnCommand => "end",
        _ => throw new ArgumentException($"Can't send {command.GetType().Name} over the network."),
    };

    public static GameCommand? Parse(string text)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;

        switch (parts[0])
        {
            case "move" when parts.Length == 4
                             && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int unit)
                             && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int q)
                             && int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int r):
                return new MoveUnitCommand(unit, new HexCoord(q, r));
            case "end" when parts.Length == 1:
                return new EndTurnCommand();
            default:
                return null;
        }
    }

    public static string Format(LogEntry entry) => $"{entry.PlayerId}:{Format(entry.Command)}";

    public static LogEntry? ParseEntry(string text)
    {
        int colon = text.IndexOf(':');
        if (colon <= 0 || !int.TryParse(text.AsSpan(0, colon), NumberStyles.Integer, CultureInfo.InvariantCulture, out int player)) return null;
        var command = Parse(text[(colon + 1)..]);
        return command is null ? null : new LogEntry(player, command);
    }
}

/// <summary>
/// The authority for one game. Commands go in through <see cref="Submit"/>; valid ones change the state and are
/// appended to the log that clients replay.
/// </summary>
public sealed class GameHost
{
    private readonly List<LogEntry> _log = new();

    public GameConfig Config { get; }
    public GameState State { get; }
    public IReadOnlyList<LogEntry> Log => _log;

    public GameHost(GameConfig config)
    {
        Config = config;
        State = config.CreateState();
    }

    public CommandResult Submit(int playerId, GameCommand command)
    {
        var result = State.Execute(playerId, command);
        if (result.Ok) _log.Add(new LogEntry(playerId, command));
        return result;
    }
}
