using Hexfront.Core;
using Xunit;

namespace Hexfront.Core.Tests;

public class SaveTests
{
    private static readonly GameConfig Config = new(MapType.Archipelago, 11, 3);

    private static GameHost PlaySomeTurns()
    {
        var host = new GameHost(Config);
        var rng = new Random(5);
        for (int step = 0; step < 120; step++)
        {
            int player = rng.Next(Config.PlayerCount);
            if (rng.Next(5) == 0) { host.Submit(player, new EndTurnCommand()); continue; }

            var unit = host.State.Units.Where(u => u.OwnerId == player).OrderBy(_ => rng.Next()).First();
            var targets = host.State.ReachableTiles(unit).Keys.ToList();
            if (targets.Count > 0) host.Submit(player, new MoveUnitCommand(unit.Id, targets[rng.Next(targets.Count)]));
        }
        return host;
    }

    [Fact]
    public void A_saved_game_loads_back_to_exactly_the_same_state()
    {
        var host = PlaySomeTurns();
        Assert.True(host.Log.Count > 20);
        Assert.True(host.State.Turn > 1);

        string text = SaveFile.Write(new SaveData(host.Config, host.Log, new string?[] { "tokenaaa1", null, "tokenccc3" }));
        var data = SaveFile.Read(text, out var readError);
        Assert.Null(readError);

        var restored = SaveFile.Restore(data!, out var restoreError);
        Assert.Null(restoreError);
        Assert.Equal(host.State.Checksum(), restored!.State.Checksum());
        Assert.Equal(host.State.Turn, restored.State.Turn);
        Assert.Equal(host.Log.Count, restored.Log.Count);
    }

    [Fact]
    public void Seat_tokens_survive_the_round_trip()
    {
        var tokens = new string?[] { "tokenaaa1", null, "tokenccc3" };
        var data = SaveFile.Read(SaveFile.Write(new SaveData(Config, new List<LogEntry>(), tokens)), out _)!;
        Assert.Equal(tokens, data.SeatTokens);
    }

    [Fact]
    public void A_restored_game_can_keep_going_and_matches_one_that_never_stopped()
    {
        var original = PlaySomeTurns();
        var restored = SaveFile.Restore(SaveFile.Read(SaveFile.Write(new SaveData(Config, original.Log, Array.Empty<string?>())), out _)!, out _)!;

        var scout = original.State.Units.First(u => u.OwnerId == 0);
        var target = original.State.ReachableTiles(scout).Keys.FirstOrDefault();
        var command = target == default ? (GameCommand)new EndTurnCommand() : new MoveUnitCommand(scout.Id, target);

        var a = original.Submit(0, command);
        var b = restored.Submit(0, command);
        Assert.Equal(a.Ok, b.Ok);
        Assert.Equal(original.State.Checksum(), restored.State.Checksum());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a save")]
    [InlineData("hexfront-save 2\nconfig Pangaea,1,2\nlog\n")]
    [InlineData("hexfront-save 1\nlog\n")]
    [InlineData("hexfront-save 1\nconfig Pangaea,1,2\nlog\n0:fly 1 2 3\n")]
    [InlineData("hexfront-save 1\nconfig Pangaea,1,2\nseat 5 abc\nlog\n")]
    [InlineData("hexfront-save 1\nconfig Pangaea,1,2\nwhat is this\nlog\n")]
    public void Damaged_saves_are_refused_with_a_message(string text)
    {
        Assert.Null(SaveFile.Read(text, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void A_save_whose_commands_no_longer_replay_is_refused()
    {
        // Player 0 tries to move one of player 1's units: legal text, illegal move.
        var host = new GameHost(new GameConfig(MapType.Continents, 42, 2));
        var theirs = host.State.Units.First(u => u.OwnerId == 1);
        string text = $"hexfront-save 1\nconfig Continents,42,2\nlog\n0:move {theirs.Id} 0 0\n";

        var data = SaveFile.Read(text, out var readError);
        Assert.Null(readError);
        Assert.Null(SaveFile.Restore(data!, out var error));
        Assert.Contains("command 1", error);
    }

    [Fact]
    public void A_save_naming_a_nonexistent_player_is_refused()
    {
        var data = SaveFile.Read("hexfront-save 1\nconfig Pangaea,1,2\nlog\n7:end\n", out _)!;
        Assert.Null(SaveFile.Restore(data, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Windows_line_endings_are_fine()
    {
        string text = SaveFile.Write(new SaveData(Config, new List<LogEntry> { new(0, new EndTurnCommand()) }, Array.Empty<string?>()))
            .Replace("\n", "\r\n");
        var data = SaveFile.Read(text, out var error);
        Assert.Null(error);
        Assert.Single(data!.Log);
    }
}
