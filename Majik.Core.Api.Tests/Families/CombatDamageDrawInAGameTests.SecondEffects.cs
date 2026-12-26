using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The six cards beside another card that changes the hit, the draw, the source or its controller.</summary>
[OwnCardRows("each card's own hit beside a second card that changes the hit, the draw, the source or its controller")]
public sealed partial class CombatDamageDrawInAGameTests
{
    private const string Enterprise = "Starship Enterprise";
    private const string April = "April, Reporter of the Weird";

    // CR 120.4b, 614.2, 615.1: the amount is what both effects leave, not the attacker's power.
    [Theory]
    [InlineData(2, Fear, 4)]
    [InlineData(4, Fear, 4)]
    [InlineData(2, "Glint-Eye Nephilim", 4)]
    [InlineData(4, "Professor Hulk", 12)]
    [InlineData(2, Enterprise, 8)]
    [InlineData(4, Enterprise, 8)]
    public async Task ADoubledHitDrawsTwiceTheCards(int seats, string name, int drawn)
    {
        using var game = NewGame(seats);
        game.Place(game.Players[1], "Furnace of Rath");
        var source = Ready(game, game.Alice, name);
        var draws = game.Record<CardDrawnEvent>();

        await Attack(game, source, game.Players[^1]);

        Assert.Equal(20 - drawn, game.Players[^1].LifeTotal);
        Assert.Equal(1 + drawn, draws.Count);
        Assert.All(draws, draw => Assert.Same(game.Alice, draw.Player));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADoubledTrampleHitDrawsForThePlayersShareOnly(int seats)
    {
        using var game = NewGame(seats);
        game.Place(game.Alice, "Gratuitous Violence");
        var hulk = Ready(game, game.Alice, "Professor Hulk");
        var defender = game.Players[^1];
        var blocker = (Permanent)game.Place(defender, "Grizzly Bears");
        game.Script(defender).QueueBlockers(new BlockPlan([new(blocker, hulk)]));
        var draws = game.Record<CardDrawnEvent>();

        await Attack(game, hulk, defender);

        // Four of the six are assigned to the player (CR 702.19b), then doubled.
        Assert.Equal(12, defender.LifeTotal);
        Assert.Equal(9, draws.Count);
    }

    // CR 121.4, 704.5b: every draw is attempted; the empty library loses, unless something replaces that draw.
    [Theory]
    [InlineData(Fear, true, false)]
    [InlineData(April, true, false)]
    [InlineData("Cold-Eyed Selkie", true, false)]
    [InlineData("Cold-Eyed Selkie", false, false)]
    [InlineData(Fear, true, true)]
    public async Task AHitForMoreThanTheLibraryHoldsLosesOnlyWhenTheDrawIsTaken(string name, bool draws, bool maniac)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest", "Forest"]), carol: new(), dave: new());
        var source = Ready(game, game.Alice, name);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, 3, 0));
        if (maniac) game.Place(game.Alice, "Laboratory Maniac");
        if (name == "Cold-Eyed Selkie") game.Script(game.Alice).QueueYesNo(draws);

        await Attack(game, source, game.Bob);

        Assert.Equal(draws && !maniac, game.Alice.HasLost);
        if (maniac) Assert.All(game.Players.Skip(1), other => Assert.True(other.HasLost));
        if (!draws) Assert.Equal(2, game.Alice.Zones.Library.Count);
    }

    // CR 121.2, 614.11: one instruction of N draws is one event for "one or more cards", then N separate draws.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADrawThatIsMadeOneLargerAddsOneCardToTheWholeHit(int seats)
    {
        using var game = NewGame(seats);
        game.Place(game.Alice, "Quantum Riddler");
        var fear = Ready(game, game.Alice, Fear);

        await Attack(game, fear, game.Players[^1]);

        // Turn draw with an empty hand: 1 + 1. Then two cards are in hand and the hit's draw is as printed.
        Assert.Equal(4, game.Alice.Zones.Hand.Count);
    }

    // CR 121.3: only draws that are allowed happen, and April still discards.
    [Theory]
    [InlineData(Fear, 1)]
    [InlineData(April, 0)]
    [InlineData("Cold-Eyed Selkie", 1)]
    public async Task ALimitOfOneDrawEachTurnStopsTheHitsDraws(string name, int hand)
    {
        using var game = NewGame(4);
        game.Place(game.Carol, "Spirit of the Labyrinth");
        var source = Ready(game, game.Alice, name);
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);

        await Attack(game, source, game.Bob);

        Assert.Equal(hand, game.Alice.Zones.Hand.Count);
        Assert.DoesNotContain(decisions.Entries, entry => entry.Decision is YesNo);
    }

    // CR 603.3a: whoever controls the source as it hits draws, not its owner.
    [Theory]
    [InlineData(2, Fear, 2)]
    [InlineData(4, "Professor Hulk", 6)]
    [InlineData(2, Enterprise, 4)]
    [InlineData(4, Enterprise, 4)]
    public async Task AStolenAttackerDrawsForTheThief(int seats, string name, int drawn)
    {
        using var game = NewGame(seats);
        var source = Ready(game, game.Bob, name);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
        if (name == Enterprise)
        {
            await game.EnterAsync(game.Bob, "Island");
            await game.ResolveAsync();
            Assert.Equal(16, source.Counters.Count(CounterType.Charge));
            await game.EnterAsync(game.Alice, "Island");
            await game.ResolveAsync();
            Assert.Equal(20, source.Counters.Count(CounterType.Charge));
        }

        await Attack(game, source, game.Bob);

        Assert.Equal(1 + drawn, game.Alice.Zones.Hand.Count);
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
    }

    // CR 707.2: a real Clone has the ability, and a token of the card has it too.
    [Theory]
    [InlineData(Fear, 2)]
    [InlineData("Glint-Eye Nephilim", 2)]
    [InlineData("Cold-Eyed Selkie", 1)]
    [InlineData("Professor Hulk", 6)]
    public async Task ACloneDrawsForItsOwnHit(string name, int drawn)
    {
        using var game = NewGame(4);
        var original = (Permanent)game.Place(game.Carol, name);
        game.Script(game.Alice).QueueFromPile(original);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        if (name == "Cold-Eyed Selkie") game.Script(game.Alice).QueueYesNo(true);

        await Attack(game, clone, game.Bob);

        Assert.Equal(20 - drawn, game.Bob.LifeTotal);
        Assert.Equal(1 + drawn, game.Alice.Zones.Hand.Count);
        Assert.Empty(game.Carol.Zones.Hand.GetCards());
    }

    // CR 603.10, 613.1f: with its abilities gone as it hits, nothing triggers.
    [Theory]
    [InlineData(Fear, false)]
    [InlineData("Professor Hulk", false)]
    [InlineData(Enterprise, false)]
    [InlineData(Fear, true)]
    [InlineData("Professor Hulk", true)]
    [InlineData(Enterprise, true)]
    public async Task AbilitiesLostBeforeTheHitDoNotDrawButLostAfterItDo(string name, bool afterTheHit)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library), new(), dave: new());
        var source = Ready(game, game.Alice, name);
        var power = source.GetEffectivePower();
        game.Script(game.Alice).QueuePriorityAt(afterTheHit ? StepStateType.CombatDamage : StepStateType.DeclareAttackers, _ =>
        {
            game.MoveOntoBattlefield(game.Bob, game.Place(game.Bob, "Dress Down", ZoneType.Hand));
            return PriorityAction.Pass;
        });

        await Attack(game, source, game.Bob);

        Assert.Equal(20 - power, game.Bob.LifeTotal);
        Assert.Equal(1 + (afterTheHit ? power : 0), game.Alice.Zones.Hand.Count);
    }

    // CR 510.2, 603.6: Hulk and its blocker deal damage at the same time, so a Hulk that dies has still triggered.
    [Fact]
    public async Task HulkDyingInTheSameHitStillDraws()
    {
        using var game = NewGame(4);
        var hulk = Ready(game, game.Alice, "Professor Hulk");
        var blocker = (Permanent)game.Place(game.Bob, "Typhoid Rats");
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, hulk)]));

        await Attack(game, hulk, game.Bob);

        Assert.Equal(ZoneType.Graveyard, hulk.Zone);
        Assert.Equal(15, game.Bob.LifeTotal);
        Assert.Equal(6, game.Alice.Zones.Hand.Count);
    }

    // CR 702.14c, 613.1d: the land's current types and the player this creature attacks.
    [Theory]
    [InlineData("Forest", "Leyline of the Guildpact", "player", false)]
    [InlineData("Forest", null, "player", true)]
    [InlineData("Breeding Pool", null, "player", false)]
    [InlineData("Breeding Pool", "Blood Moon", "player", true)]
    [InlineData("Island", null, "planeswalker", false)]
    [InlineData("other", null, "player", true)]
    public async Task IslandwalkReadsTheDefendingPlayersCurrentLands(string land, string? changer, string at, bool blockable)
    {
        using var game = NewGame(4);
        var selkie = Ready(game, game.Alice, "Cold-Eyed Selkie");
        game.Script(game.Alice).QueueYesNo(false);
        game.Place(land == "other" ? game.Bob : game.Players[3], land == "other" ? "Island" : land);
        if (changer is not null) game.Place(game.Players[3], changer);
        var blocker = (Permanent)game.Place(game.Players[3], "Grizzly Bears");
        object target = at == "planeswalker" ? game.Place(game.Players[3], "Jace Beleren") : game.Players[3];
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);

        await Attack(game, selkie, target);

        var block = Assert.Single(decisions.Entries.Select(entry => entry.Decision).OfType<DeclareBlockers>(),
            decision => decision.For == game.Players[3]);
        Assert.Equal(blockable, block.Request.Check(new BlockPlan([new(blocker, selkie)])) is null);
    }

    // CR 506.4, 722.2b: a ship that drops below the number leaves combat for good, and getting the counters back does
    // not put it back.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AShipThatLosesAndRegainsItsCountersInCombatDrawsNothing(int seats, bool regains)
    {
        using var game = NewGame(seats);
        var ship = Ready(game, game.Alice, Enterprise);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            ship.Counters.Remove(CounterType.Charge, 1);
            Assert.False(ship.IsEffectivelyCreature());
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            if (regains) ship.Counters.Add(CounterType.Charge, 1);
            Assert.Equal(regains, ship.IsEffectivelyCreature());
            return PriorityAction.Pass;
        });
        var hits = game.Record<CombatDamageDealtEvent>();

        await Attack(game, ship, game.Players[^1]);

        Assert.Empty(hits);
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
        Assert.Equal(regains ? 16 : 15, ship.Counters.Count(CounterType.Charge));
    }

    // CR 614.1a, 122.6: Landfall's counters are doubled or halved by the usual effects.
    [Theory]
    [InlineData("Doubling Season", true, 8)]
    [InlineData("Vorinclex, Monstrous Raider", true, 8)]
    [InlineData("Vorinclex, Monstrous Raider", false, 2)]
    [InlineData("Winding Constrictor", true, 5)]
    [InlineData("Solemnity", false, 0)]
    public async Task LandfallCountersPassThroughReplacements(string other, bool yours, int counters)
    {
        using var game = NewGame(4);
        var ship = (Permanent)game.Place(game.Alice, Enterprise);
        game.Place(yours ? game.Alice : game.Bob, other);

        await game.EnterAsync(game.Alice, "Island");
        await game.ResolveAsync();

        Assert.Equal(counters, ship.Counters.Count(CounterType.Charge));
    }

    [Fact]
    public async Task ACloneOfTheChargedShipStartsWithNoCountersAndChargesFromItsOwnControllersLands()
    {
        using var game = NewGame(4);
        var ship = Ready(game, game.Bob, Enterprise);
        game.Script(game.Alice).QueueFromPile(ship);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, clone.Zone);
        Assert.False(clone.IsEffectivelyCreature());
        for (var land = 0; land < 4; land++)
        {
            Assert.False(clone.IsEffectivelyCreature());
            await game.EnterAsync(game.Alice, "Island");
            await game.ResolveAsync();
        }

        Assert.Equal(16, clone.Counters.Count(CounterType.Charge));
        Assert.Equal(16, ship.Counters.Count(CounterType.Charge));
        Assert.True(clone.HasEffectiveKeyword("Flying"));
        await Attack(game, clone, game.Players[3]);
        Assert.Equal(16, game.Players[3].LifeTotal);
        Assert.Equal(5, game.Alice.Zones.Hand.Count);
    }

    private static Permanent Ready(TestGame game, Player controller, string name)
    {
        var source = (Permanent)game.Place(controller, name);
        if (name == Enterprise) source.Counters.Add(CounterType.Charge, 16);
        return source;
    }
}
