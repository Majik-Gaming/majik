using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class RaidAndScaleguardThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Deadeye Tormentor", 1, OpponentWordings.TargetOpponent)]
    [ThreeSeatCase("Mardu Skullhunter", 2, OpponentWordings.TargetOpponent)]
    public async Task RaidCanMakeTheOtherOpponentDiscard(string card)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new());
        var you = game.Alice;
        var carol = game.Carol!;
        var spell = game.Place(you, card, ZoneType.Hand);
        var first = game.Place(game.Bob, "Island", ZoneType.Hand);
        var second = game.Place(carol, "Forest", ZoneType.Hand);
        DeclareAgainstBob(game);
        ChooseCarol(game);
        game.Script(carol).QueueFromHand(second);
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            game.AddMana(you, "CCB");
            return new PriorityAction.CastSpell(spell, []);
        });

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Battlefield, spell.Zone);
        Assert.Equal(ZoneType.Hand, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
    }

    [Fact]
    [ThreeSeatProof("Navigator's Ruin", 1, OpponentWordings.TargetOpponent)]
    public async Task RaidCanMillTheOtherOpponent()
    {
        var library = new TestSeat(Deck: ["Forest", "Island", "Plains", "Swamp", "Mountain"]);
        using var game = new TestGame(library, library, library);
        game.Place(game.Alice, "Navigator's Ruin");
        DeclareAgainstBob(game);
        ChooseCarol(game);

        await game.RunTurnAsync(game.Alice);

        Assert.Empty(game.Bob.Zones.Graveyard.CardsView);
        Assert.Equal(5, game.Bob.Zones.Library.Count);
        Assert.Equal(4, game.Carol!.Zones.Graveyard.Count);
        Assert.Equal(1, game.Carol.Zones.Library.Count);
    }

    [Fact]
    [ThreeSeatProof("Elite Scaleguard", 2, OpponentWordings.DefendingPlayer)]
    public async Task OnlyTheCounteredAttackersDefendingPlayerSuppliesTargets()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new());
        var you = game.Alice;
        var carol = game.Carol!;
        game.Place(you, "Elite Scaleguard");
        var marked = (Permanent)game.Place(you, "Grizzly Bears");
        var unmarked = (Permanent)game.Place(you, "Grizzly Bears");
        var bobs = (Permanent)game.Place(game.Bob, "Hill Giant");
        var carols = (Permanent)game.Place(carol, "Hill Giant");
        using (game.Game.EnterScope()) CountersService.Add(marked, CounterType.PlusOnePlusOne);
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(marked, carol), new(unmarked, game.Bob)]));
        script.OtherTargets = request =>
        {
            // CR 508.5: defending player is specific to the creature that caused the trigger.
            Assert.Same(carols, Assert.Single(request.LegalCandidates));
            return [carols];
        };

        await game.RunTurnAsync(you);

        Assert.Single(script.TargetRequestsSeen);
        Assert.True(carols.IsTapped);
        Assert.False(bobs.IsTapped);
    }

    private static void DeclareAgainstBob(TestGame game)
    {
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
    }

    private static void ChooseCarol(TestGame game)
    {
        var carol = game.Carol!;
        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.Equivalent(new[] { game.Bob, carol }, request.LegalCandidates, strict: true);
            return [carol];
        });
    }
}
