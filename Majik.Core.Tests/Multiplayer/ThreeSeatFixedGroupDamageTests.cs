using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatFixedGroupDamageTests
{
    private const OpponentWordings Each = OpponentWordings.EachPlayer;

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Blockbuster", 1, Each, "1R", 3, "tapped")]
    [ThreeSeatCase("Bloodfire Colossus", 1, Each, "R", 6, "all")]
    [ThreeSeatCase("Conductor of Cacophony", 2, Each, "B", 1, "all")]
    [ThreeSeatCase("Festering Evil", 2, Each, "BB", 3, "all")]
    [ThreeSeatCase("Hammerfist Giant", 1, Each, "", 4, "ground")]
    [ThreeSeatCase("Infected Vermin", 1, Each, "2B", 1, "all")]
    [ThreeSeatCase("Infected Vermin", 2, Each, "3B", 3, "all")]
    [ThreeSeatCase("Pestilence Demon", 2, Each, "B", 1, "all")]
    [ThreeSeatCase("Rockcaster Platoon", 1, Each, "4G", 2, "flying")]
    [ThreeSeatCase("Skirk Fire Marshal", 2, Each, "", 10, "all")]
    [ThreeSeatCase("Thrashing Wumpus", 1, Each, "B", 1, "all")]
    public async Task TheActivationHitsAllThreeSeatsAndOnlyItsNamedCreatures(
        string name, string mana, int amount, string group)
    {
        using var game = new TestGame(carol: new());
        var (ground, flyers) = Board(game);
        var source = (Permanent)game.Place(game.Alice, name);
        source.ClearSummoningSickness();
        if (name == "Conductor of Cacophony") source.Counters.Add(CounterType.PlusOnePlusOne, 2);
        if (name == "Infected Vermin" && amount == 3)
            for (var i = 0; i < 7; i++) game.Place(game.Alice, "Swamp", ZoneType.Graveyard);
        if (name == "Skirk Fire Marshal")
            for (var i = 0; i < 4; i++) game.Place(game.Alice, "Woodland Changeling");
        if (group == "tapped") foreach (var card in ground) card.Tap();

        var index = name == "Infected Vermin" && amount == 3 ? 1 : 0;
        var ability = source.Abilities.OfType<ActivatedAbility>().ElementAt(index);
        if (mana.Length > 0) game.AddMana(game.Alice, mana);
        game.Script(game.Alice).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
        var damage = game.Record<DamageDealtEvent>();
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();

        AssertPlayers(game, damage, amount);
        AssertGroup(damage, ground, group != "flying", amount);
        AssertGroup(damage, flyers, group is "flying" or "all", amount);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Magma Giant", 1, Each, "entry", 2)]
    [ThreeSeatCase("Magma Phoenix", 2, Each, "death", 3)]
    [ThreeSeatCase("Festering Evil", 1, Each, "upkeep", 1)]
    [ThreeSeatCase("Plague Spitter", 1, Each, "upkeep", 1)]
    [ThreeSeatCase("Plague Spitter", 2, Each, "death", 1)]
    public async Task TheFiringHitsAllThreeSeatsAndTheirCreatures(string name, string fire, int amount)
    {
        using var game = new TestGame(carol: new());
        var (ground, flyers) = Board(game);
        var damage = game.Record<DamageDealtEvent>();
        if (fire == "entry") await game.EnterAsync(game.Alice, name);
        else
        {
            var source = (Permanent)game.Place(game.Alice, name);
            if (fire == "death") game.Leave(source, ZoneType.Graveyard);
            else await game.BeginStepAsync(StepStateType.Upkeep);
        }
        await game.ResolveAsync();

        AssertPlayers(game, damage, amount);
        AssertGroup(damage, ground, true, amount);
        AssertGroup(damage, flyers, true, amount);
    }

    [Fact, ThreeSeatProof("Noxious Field", 2, Each)]
    [Trait("ReleaseCohort", "check")]
    public async Task NoxiousFieldLetsTheEnchantedLandDamageEverySeatAndCreature()
    {
        using var game = new TestGame(carol: new());
        var (ground, flyers) = Board(game);
        var land = (Permanent)game.Place(game.Bob, "Swamp");
        var aura = game.Place(game.Alice, "Noxious Field", ZoneType.Hand);
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice,
            auraEntry: AuraEntry.AttachedTo(land));
        game.CheckStateBasedActions();
        var damage = game.Record<DamageDealtEvent>();

        Assert.True(await game.ActivateAsync(game.Bob, Assert.Single(land.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();

        Assert.True(land.IsTapped);
        AssertPlayers(game, damage, 1);
        AssertGroup(damage, ground, true, 1);
        AssertGroup(damage, flyers, true, 1);
        Assert.All(damage, hit => Assert.Same(land, hit.SourceCard));
    }

    private static (Permanent[] Ground, Permanent[] Flyers) Board(TestGame game) =>
        ([.. game.Players.Select(seat => (Permanent)game.Place(seat, "Grizzly Bears"))],
            [.. game.Players.Select(seat => (Permanent)game.Place(seat, "Serra Angel"))]);

    private static void AssertPlayers(TestGame game, List<DamageDealtEvent> damage, int amount)
    {
        foreach (var seat in game.Players)
        {
            Assert.Equal(20 - amount, seat.LifeTotal);
            Assert.Equal(amount, Assert.Single(damage, hit => hit.TargetPlayer == seat).Amount);
        }
    }

    private static void AssertGroup(List<DamageDealtEvent> damage, Permanent[] cards, bool named, int amount)
    {
        foreach (var card in cards)
        {
            if (named) Assert.Equal(amount, Assert.Single(damage, hit => hit.TargetCard == card).Amount);
            else Assert.DoesNotContain(damage, hit => hit.TargetCard == card);
        }
    }
}
