using System.Text;

namespace Hexfront.Core;

/// <summary>
/// Everything needed to resume a game: its setup, every accepted command, and (for online games) which seat
/// belongs to which returning player. Because the game is deterministic, replaying the commands rebuilds the
/// exact state.
/// </summary>
public sealed record SaveData(GameConfig Config, IReadOnlyList<LogEntry> Log, IReadOnlyList<string?> SeatTokens);

/// <summary>
/// The save file is plain text so it is easy to inspect and to keep in git:
/// <code>
/// hexfront-save 1
/// config Continents,7,2
/// seat 0 3f9a...
/// seat 1 -
/// log
/// 0:move 2 4 16
/// 0:end
/// </code>
/// A save is only guaranteed to load on the same version of the rules it was made with: if the rules change,
/// an old log may stop replaying, and loading reports that instead of loading something wrong.
/// </summary>
public static class SaveFile
{
    private const string Header = "hexfront-save 1";

    public static string Write(SaveData data)
    {
        var sb = new StringBuilder();
        sb.Append(Header).Append('\n');
        sb.Append("config ").Append(data.Config.Encode()).Append('\n');
        for (int i = 0; i < data.SeatTokens.Count; i++)
            sb.Append("seat ").Append(i).Append(' ').Append(data.SeatTokens[i] ?? "-").Append('\n');
        sb.Append("log\n");
        foreach (var entry in data.Log) sb.Append(CommandText.Format(entry)).Append('\n');
        return sb.ToString();
    }

    /// <summary>Parses a save. This checks the format only; use <see cref="Restore"/> to check the game replays.</summary>
    public static SaveData? Read(string text, out string? error)
    {
        error = null;
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (lines.Count == 0 || lines[0] != Header)
        {
            error = "This isn't a save file from this version of the game.";
            return null;
        }

        GameConfig? config = null;
        var tokens = new List<string?>();
        var log = new List<LogEntry>();
        bool inLog = false;

        for (int i = 1; i < lines.Count; i++)
        {
            string line = lines[i];
            if (line.Length == 0) continue;

            if (inLog)
            {
                var entry = CommandText.ParseEntry(line);
                if (entry is null) { error = $"The save is damaged (line {i + 1})."; return null; }
                log.Add(entry.Value);
            }
            else if (line == "log")
            {
                inLog = true;
            }
            else if (line.StartsWith("config "))
            {
                config = GameConfig.Decode(line["config ".Length..]);
                if (config is null) { error = "The save has an unreadable game setup."; return null; }
            }
            else if (line.StartsWith("seat "))
            {
                var parts = line.Split(' ');
                if (parts.Length != 3 || !int.TryParse(parts[1], out int seat) || seat != tokens.Count)
                {
                    error = $"The save is damaged (line {i + 1}).";
                    return null;
                }
                tokens.Add(parts[2] == "-" ? null : parts[2]);
            }
            else
            {
                error = $"The save is damaged (line {i + 1}).";
                return null;
            }
        }

        if (config is null) { error = "The save has no game setup."; return null; }
        if (tokens.Count > config.PlayerCount) { error = "The save lists more seats than players."; return null; }
        return new SaveData(config, log, tokens);
    }

    /// <summary>Rebuilds the game from a save, or explains why that isn't possible (for example, after a rules change).</summary>
    public static GameHost? Restore(SaveData data, out string? error)
    {
        error = null;
        var host = new GameHost(data.Config);
        for (int i = 0; i < data.Log.Count; i++)
        {
            var entry = data.Log[i];
            if (entry.PlayerId < 0 || entry.PlayerId >= data.Config.PlayerCount)
            {
                error = $"The save refers to a player that doesn't exist (command {i + 1}).";
                return null;
            }

            var result = host.Submit(entry.PlayerId, entry.Command);
            if (!result.Ok)
            {
                error = $"The save no longer replays: command {i + 1} was rejected ({result.Error}). It may be from an older version of the game.";
                return null;
            }
        }
        return host;
    }
}
