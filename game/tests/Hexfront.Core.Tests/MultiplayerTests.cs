using Hexfront.Core;
using Xunit;

namespace Hexfront.Core.Tests;

public class MultiplayerTests
{
    private static readonly GameConfig Config = new(MapType.Continents, 42, 2);

    [Fact]
    public void Commands_survive_a_trip_through_text()
    {
        var move = new MoveUnitCommand(14, new HexCoord(3, -2));
        Assert.Equal(move, CommandText.Parse(CommandText.Format(move)));
        Assert.Equal(new EndTurnCommand(), CommandText.Parse(CommandText.Format(new EndTurnCommand())));

        var entry = new LogEntry(5, move);
        Assert.Equal(entry, CommandText.ParseEntry(CommandText.Format(entry)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("jump 1 2 3")]
    [InlineData("move 1 2")]
    [InlineData("move a b c")]
    [InlineData("end now")]
    public void Garbage_is_rejected_not_crashed_on(string text)
    {
        Assert.Null(CommandText.Parse(text));
    }

    [Fact]
    public void Garbage_log_entries_are_rejected()
    {
        Assert.Null(CommandText.ParseEntry("nonsense"));
        Assert.Null(CommandText.ParseEntry("x:end"));
        Assert.Null(CommandText.ParseEntry("1:fly"));
    }

    [Fact]
    public void Config_round_trips()
    {
        Assert.Equal(Config, GameConfig.Decode(Config.Encode()));
        Assert.Null(GameConfig.Decode("Continents,42"));
        Assert.Null(GameConfig.Decode("Nonsense,1,2"));
        Assert.Null(GameConfig.Decode("Pangaea,1,99"));
    }

    [Fact]
    public void Rejected_commands_are_not_logged()
    {
        var host = new GameHost(Config);
        var theirUnit = host.State.Units.First(u => u.OwnerId == 1);

        var result = host.Submit(0, new MoveUnitCommand(theirUnit.Id, theirUnit.Position));

        Assert.False(result.Ok);
        Assert.Empty(host.Log);
    }

    /// <summary>
    /// The core promise of the networking design: a client that rebuilds the game from the config and replays
    /// the server's log ends in exactly the same state as the server, at every step.
    /// </summary>
    [Fact]
    public void A_replica_that_replays_the_log_matches_the_host_exactly()
    {
        var host = new GameHost(Config);
        var replica = Config.CreateState();
        Assert.Equal(host.State.Checksum(), replica.Checksum());

        var rng = new Random(1234);
        int applied = 0;
        for (int step = 0; step < 400; step++)
        {
            int player = rng.Next(2);
            GameCommand command;
            var mine = host.State.Units.Where(u => u.OwnerId == player).ToList();

            if (rng.Next(6) == 0)
            {
                command = new EndTurnCommand();
            }
            else
            {
                // Aim at tiles this player has explored, so most orders are legal.
                var unit = mine[rng.Next(mine.Count)];
                var vis = host.State.VisibilityOf(player);
                var targets = unit.Position.Range(6).Where(h => host.State.Map.Contains(h) && vis.IsExplored(host.State.Map.IndexOf(h))).ToList();
                command = new MoveUnitCommand(unit.Id, targets[rng.Next(targets.Count)]);
            }

            // Send it the way the network would: as text, to a server that may reject it.
            var parsed = CommandText.Parse(CommandText.Format(command))!;
            var result = host.Submit(player, parsed);
            if (!result.Ok) continue;

            applied++;
            var entry = host.Log[^1];
            var replayResult = replica.Execute(entry.PlayerId, entry.Command);
            Assert.True(replayResult.Ok, "replica rejected a command the host accepted");
            Assert.Equal(host.State.Checksum(), replica.Checksum());
        }

        Assert.True(applied > 60, $"only {applied} commands were accepted; the test isn't exercising enough");
        Assert.True(host.State.Turn > 1, "the game never advanced a turn");
    }

    [Fact]
    public void A_late_joiner_can_catch_up_from_the_whole_log()
    {
        var host = new GameHost(Config);
        var scout = host.State.Units.First(u => u.OwnerId == 0 && u.Type == UnitType.Scout);
        var reachable = host.State.ReachableTiles(scout).Keys.First();

        Assert.True(host.Submit(0, new MoveUnitCommand(scout.Id, reachable)).Ok);
        Assert.True(host.Submit(0, new EndTurnCommand()).Ok);
        Assert.True(host.Submit(1, new EndTurnCommand()).Ok);

        var late = Config.CreateState();
        foreach (var entry in host.Log) Assert.True(late.Execute(entry.PlayerId, entry.Command).Ok);

        Assert.Equal(host.State.Checksum(), late.Checksum());
        Assert.Equal(2, late.Turn);
    }

    [Fact]
    public void The_checksum_notices_when_states_differ()
    {
        var a = Config.CreateState();
        var b = Config.CreateState();
        Assert.Equal(a.Checksum(), b.Checksum());

        var scout = b.Units.First(u => u.OwnerId == 0 && u.Type == UnitType.Scout);
        Assert.True(b.Execute(0, new MoveUnitCommand(scout.Id, b.ReachableTiles(scout).Keys.First())).Ok);

        Assert.NotEqual(a.Checksum(), b.Checksum());
    }
}
