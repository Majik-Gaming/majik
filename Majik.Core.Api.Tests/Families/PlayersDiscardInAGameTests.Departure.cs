using Majik.Core.Abilities;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PlayersDiscardInAGameTests
{
    [Fact]
    public async Task ASeatLeavingDuringItsPrivateQuestionDoesNotStopTheRemainingSeats()
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        DiscardInstructionGame.FillHands(game);
        var discarded = game.Record<DiscardedEvent>();
        Task? departure = null;
        game.Script(game.Bob).QueueFromHand(options =>
        {
            departure = game.Game.ConcedeWhenNextChecked(game.Bob);
            return options[0];
        });

        await ScenarioKit.Cast(game, game.Alice, "Delirium Skeins", "2B");
        await game.ResolveAsync();

        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.True(game.Bob.HasLost);
        Assert.Equal(9, discarded.Count);
        Assert.All(discarded, item => Assert.NotSame(game.Bob, item.Player));
        Assert.Single(discarded.Select(item => item.Together).Distinct());
    }

    // CR 800.4a: who has chosen already, or has yet to choose, may leave while another player is asked.
    [Theory]
    [InlineData(1, 2)]
    [InlineData(3, 2)]
    [InlineData(1, 0)]
    public async Task ASeatLeavingDuringAnotherSeatsQuestionTakesOnlyItsOwnDiscards(int leaver, int asked)
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        DiscardInstructionGame.FillHands(game);
        game.SetTurn(game.Bob);
        var discarded = game.Record<DiscardedEvent>();
        Task? departure = null;
        game.Script(game.Players[asked]).QueueFromHand(options =>
        {
            departure = game.Game.ConcedeWhenNextChecked(game.Players[leaver]);
            return options[0];
        });

        await ScenarioKit.Cast(game, game.Bob, "Delirium Skeins", "2B");
        await game.ResolveAsync();

        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.All(game.Players, seat =>
            Assert.Equal(seat == game.Players[leaver] ? 0 : 3, discarded.Count(item => item.Player == seat)));
        Assert.Single(discarded.Select(item => item.Together).Distinct());
    }

    // CR 101.4: a player who stops early ends only their own choices.
    [Fact]
    public async Task StoppingEarlyEndsOnlyThatPlayersChoices()
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        DiscardInstructionGame.FillHands(game);
        game.SetTurn(game.Bob);
        int[] stops = [1, 0, 2, 2];
        var asked = new List<int>();
        for (var seat = 0; seat < stops.Length; seat++)
            for (var question = 0; question < Math.Min(2, stops[seat] + 1); question++)
            {
                var (who, picks) = (seat, question < stops[seat]);
                game.Script(game.Players[seat]).QueueFromHand(options =>
                {
                    asked.Add(who);
                    return picks ? options[0] : null;
                });
            }
        var discarded = game.Record<DiscardedEvent>();
        var resolution = ResolutionContext.For(game.Bob, null, game.Context(game.Bob), chosenTargets: null);

        using (game.Game.EnterScope())
            await DiscardChoice.EachAsync(resolution, game.Players, new DiscardRule(2) { UpTo = true });

        Assert.Equal([1, 2, 2, 3, 3, 0, 0], asked);
        Assert.Equal(stops, game.Players.Select(seat => discarded.Count(item => item.Player == seat)));
        Assert.Single(discarded.Select(item => item.Together).Distinct());
    }

    [Fact]
    public async Task AReplacementIntoTheBattlefieldStillDiscardsAndOneThatStopsTheMoveDoesNot()
    {
        using var game = new TestGame();
        var entering = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        var held = game.Place(game.Bob, "Island", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == entering && move.FromZone == ZoneType.Hand && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Battlefield }));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == held && move.FromZone == ZoneType.Hand && move.ToZone == ZoneType.Graveyard,
            (_, _) => null));
        var discarded = game.Record<DiscardedEvent>();

        await ScenarioKit.Cast(game, game.Alice, "Mind Rot", "2B", game.Bob);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, entering.Zone);
        Assert.Equal(ZoneType.Hand, held.Zone);
        Assert.Same(entering, Assert.Single(discarded).Card);
    }
}
