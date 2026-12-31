using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class WatchedCombatHitThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Edric, Spymaster of Trest", 1, OpponentWordings.AnOpponent, true)]
    [ThreeSeatCase("Keen Sense", 2, OpponentWordings.AnOpponent, false)]
    [ThreeSeatCase("Ophidian Eye", 3, OpponentWordings.AnOpponent, false)]
    [ThreeSeatCase("Sleeper's Robe", 3, OpponentWordings.AnOpponent, false)]
    public async Task AHitOnAnotherOpponentGivesThePrintedPlayerTheDraw(string card, bool dealerChooses)
    {
        var seat = new TestSeat(Deck: ["Forest", "Island", "Mountain"]);
        using var game = new TestGame(seat, seat, seat);
        var watcher = (Permanent)game.Place(game.Alice, card);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        host.ClearSummoningSickness();
        if (!dealerChooses) watcher.AttachAura(host);
        var chooser = dealerChooses ? game.Bob : game.Alice;
        var bystander = dealerChooses ? game.Alice : game.Bob;
        game.Script(chooser).QueueYesNo(true);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(host, game.Carol)]));

        await game.RunTurnAsync(game.Bob);

        Assert.Single(game.Script(chooser).YesNoAsked);
        Assert.Empty(game.Script(bystander).YesNoAsked);
        Assert.Equal(18, game.Carol.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("Latulla's Orders", 3, OpponentWordings.DefendingPlayer)]
    public async Task OnlyTheDefendingPlayersArtifactCanBeChosen()
    {
        using var game = new TestGame(new(), new(Deck: ["Forest"]), new());
        var aura = (Permanent)game.Place(game.Alice, "Latulla's Orders");
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var target = game.Place(game.Carol, "Sol Ring");
        var other = game.Place(game.Bob, "Sol Ring");
        host.ClearSummoningSickness();
        aura.AttachAura(host);
        game.Script(game.Alice).QueueTargetChoice(prompt =>
        {
            Assert.Same(target, Assert.Single(prompt.LegalCandidates));
            return [target];
        });
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(host, game.Carol)]));

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
    }
}
