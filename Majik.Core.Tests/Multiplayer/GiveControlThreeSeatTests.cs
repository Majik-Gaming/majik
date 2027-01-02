using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class GiveControlThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Harmless Offering", 1, OpponentWordings.TargetOpponent, "CCR")]
    [ThreeSeatCase("Wrong Turn", 1, OpponentWordings.TargetOpponent, "CCU")]
    public async Task TheChosenOpponentAloneGetsTheChosenPermanent(string name, string mana)
    {
        using var game = new TestGame(carol: new());
        var caster = game.Alice;
        var recipient = game.Carol!;
        var given = (Permanent)game.Place(caster, "Grizzly Bears");
        var otherCreature = (Permanent)game.Place(game.Bob, "Hill Giant");
        var spell = game.Place(caster, name, ZoneType.Hand);
        game.SetTurn(caster);
        game.AddMana(caster, mana);

        Assert.True(await game.CastAsync(caster, spell, recipient, given));
        var slots = game.Script(caster).TargetRequestsSeen;
        Assert.Equal(2, slots.Count);
        Assert.Equal<object>([game.Bob, recipient], slots[0].LegalCandidates);
        await game.ResolveAsync();

        Assert.Same(recipient, given.Controller);
        Assert.Same(caster, given.Owner);
        Assert.Same(game.Bob, otherCreature.Controller);
    }

    [Fact]
    [ThreeSeatProof("Goblin Cadets", 1, OpponentWordings.TargetOpponent)]
    public async Task TheCadetsCanGoToAnOpponentOutsideTheirCombat()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new());
        var cadets = (Permanent)game.Place(game.Alice, "Goblin Cadets");
        var blocker = (Permanent)game.Place(game.Bob, "Hill Giant");
        cadets.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(cadets, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, cadets)]));
        game.Script(game.Alice).QueueTargets([game.Carol]);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal<object>([game.Bob, game.Carol!], Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        Assert.Same(game.Carol, cadets.Controller);
        Assert.Same(game.Bob, blocker.Controller);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("Humble Defector", 1, OpponentWordings.TargetOpponent)]
    public async Task TheDefectorsOldControllerDrawsBeforeTheChosenSeatTakesIt()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Island", "Mountain"]), carol: new());
        var defector = (Permanent)game.Place(game.Alice, "Humble Defector");
        defector.ClearSummoningSickness();
        game.SetTurn(game.Alice);

        Assert.True(await game.ActivateAsync(game.Alice, defector.Abilities.OfType<ActivatedAbility>().Single(), game.Carol!));
        await game.ResolveAsync();

        Assert.Equal<object>([game.Bob, game.Carol!], Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        Assert.Same(game.Carol, defector.Controller);
        Assert.Equal(2, game.Alice.Zones.Hand.CardsView.Count);
        Assert.Empty(game.Bob.Zones.Hand.CardsView);
        Assert.Empty(game.Carol!.Zones.Hand.CardsView);
    }

    [Theory]
    [ThreeSeatCase("Jinxed Idol", 2, OpponentWordings.TargetOpponent, false)]
    [ThreeSeatCase("Sleeper Agent", 1, OpponentWordings.TargetOpponent, true)]
    public async Task OnlyTheChosenThirdSeatInheritsTheUpkeepDamage(string name, bool onEntry)
    {
        using var game = new TestGame(carol: new());
        var recipient = game.Carol!;
        game.SetTurn(game.Alice);
        var gift = game.Place(game.Alice, name, onEntry ? ZoneType.Hand : ZoneType.Battlefield);
        if (onEntry)
        {
            game.AddMana(game.Alice, "B");
            game.Script(game.Alice).QueueTargets([recipient]);
            Assert.True(await game.CastAsync(game.Alice, gift));
        }
        else
        {
            var food = game.Place(game.Alice, "Grizzly Bears");
            game.Script(game.Alice).QueueChoice(_ => [food]);
            Assert.True(await game.ActivateAsync(game.Alice, gift.Abilities.OfType<ActivatedAbility>().Single(), recipient));
            Assert.Equal(ZoneType.Graveyard, food.Zone);
        }
        await game.ResolveAsync();

        Assert.Equal<object>([game.Bob, recipient], Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        var permanent = Assert.IsAssignableFrom<Permanent>(gift);
        Assert.Same(recipient, permanent.Controller);
        Assert.Same(game.Alice, permanent.Owner);
        foreach (var seat in game.Players)
        {
            game.SetTurn(seat);
            await game.BeginStepAsync(StepStateType.Upkeep);
        }
        Assert.Equal([20, 20, 18], game.Players.Select(seat => seat.LifeTotal));
    }
}
