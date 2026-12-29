using Majik.Core.Effects;
using Majik.Core.Events;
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
