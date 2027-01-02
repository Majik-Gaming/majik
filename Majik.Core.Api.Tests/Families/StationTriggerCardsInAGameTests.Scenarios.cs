using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StationTriggerCardsInAGameTests
{
    internal static Task PlayPrintedTrigger(string name, int seats) => name switch
    {
        LinkedCreatureReturnInAGameTests.Ship => new LinkedCreatureReturnInAGameTests().TheWholeShipStoresAndReturnsItsCreatures(seats),
        CreatedTokenFateInAGameTests.Cruiser =>
            new CreatedTokenFateInAGameTests().CruiserCreatesItsWarriorAtThreeAndBecomesAFlyerAtEight(seats),
        CreatedTokenFateInAGameTests.Stargazer =>
            new CreatedTokenFateInAGameTests().StargazerAttacksWithItsTokenOnlyWhenStationed(seats, stationed: true),
        Galileo => GalileoAttack(seats, 7),
        Enterprise => new StationTriggerCardsInAGameTests().EnterpriseDrawsOnlyFromItsOwnHitAtSixteen(seats, "prevented"),
        CombatDamageToOtherOpponentsInAGameTests.Prometheus =>
            new CombatDamageToOtherOpponentsInAGameTests().StationedPrometheusDealsTheActualHitToTheOtherOpponents(seats),
        Dreadnought => new StationTriggerCardsInAGameTests().DawnsireOnlyTriggersAtTen(seats, "creature"),
        Seedship => new StationTriggerCardsInAGameTests().SeedshipOffersACreatureOnlyWhenStationed(seats, true),
        Vessel => new StationTriggerCardsInAGameTests().VesselPaysForArtifactsAndTriggersOnlyOnCasts(seats),
        ResearchCraft => new StationTriggerCardsInAGameTests().ResearchCraftDrawsThenChargesAndCountsItsArtifacts(seats),
        "Specimen Freighter" => SpecimenFreighterMillsTheDefender(seats),
        Labship => LabshipAnimatesOnlyAnotherArtifactYouControl(seats),
        _ => throw new InvalidOperationException($"No station trigger game for {name}."),
    };

    private static TestGame Seats(int seats) => Table.New(deck: ["Wastes", "Wastes", "Wastes"], atLeast: seats);

    private const string Labship = "Synthesizer Labship";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Labship, 1)]
    [Validates(Labship, 2)]
    [Validates(Labship, 3)]
    public static async Task LabshipAnimatesOnlyAnotherArtifactYouControl(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var ship = (Permanent)game.Place(you, Labship, ZoneType.Hand);
        var artifact = (Permanent)game.Place(you, "Sol Ring");
        var theirs = (Permanent)game.Place(game.Players.Last(), "Sol Ring");
        game.AddMana(you, "{U}");
        Assert.True(await game.CastAsync(you, ship));
        await game.ResolveAsync();

        Assert.False(ship.IsEffectivelyCreature());
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Empty(game.Script(you).TargetRequestsSeen);

        // CR 702.184a, 722.2a: the two counters from a 2/2 turn on the combat ability.
        game.SetTurn(you);
        await Station(game, ship, threshold: 2);
        game.Script(you).QueueTargetChoice(request =>
        {
            Assert.Equal(0, request.MinTargets);
            Assert.Equal(1, request.MaxTargets);
            Assert.Same(artifact, Assert.Single(request.LegalCandidates));
            return [artifact];
        });
        var watchedEndStep = false;
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            Assert.False(ship.IsEffectivelyCreature());
            Assert.False(theirs.IsEffectivelyCreature());
            Assert.True(artifact.IsEffectivelyCreature());
            Assert.True(artifact.HasType(CardType.Artifact));
            Assert.True(artifact.HasEffectiveKeyword("Flying"));
            Assert.Equal((2, 2), (artifact.GetEffectivePower(), artifact.GetEffectiveToughness()));
            watchedEndStep = true;
            return PriorityAction.Pass;
        });
        await game.PlayOnAsync(you, turn: 1, lastTurn: 1);
        Assert.True(watchedEndStep);
        Assert.Single(game.Script(you).TargetRequestsSeen);
        Assert.False(artifact.IsEffectivelyCreature());

        game.SetTurn(you, turn: 2);
        await Station(game, ship, threshold: 9);
        Assert.True(ship.IsEffectivelyCreature());
        Assert.True(ship.HasEffectiveKeyword("Flying"));
        Assert.True(ship.HasEffectiveKeyword("Vigilance"));
        Assert.Equal((4, 4), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));
        game.Script(you).QueueTargets([]);
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Equal(2, game.Script(you).TargetRequestsSeen.Count);
        Assert.False(artifact.IsEffectivelyCreature());
    }

    // CR 702.184a. The same Station activation gets each ship the last two counters from a real payer.
    private static async Task Station(TestGame game, Permanent ship, int threshold)
    {
        var payer = (Permanent)game.Place(game.Alice, Bear);
        Charge(ship, threshold - 2);
        var station = Assert.Single(ship.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActivateAsync(game.Alice, station));
        await game.ResolveAsync();
        Assert.True(payer.IsTapped);
        Assert.Equal(threshold, ship.Counters.Count(CounterType.Charge));
    }

    private static void Charge(Permanent ship, int count)
    {
        var delta = count - ship.Counters.Count(CounterType.Charge);
        if (delta > 0) ship.Counters.Add(CounterType.Charge, delta);
        if (delta < 0) ship.Counters.Remove(CounterType.Charge, -delta);
    }

    private static void Attack(TestGame game, params Permanent[] attackers)
    {
        foreach (var attacker in attackers) attacker.HasSummoningSickness = false;
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [.. attackers.Select(a => new AttackerDeclaration(a, game.Bob))]));
    }

    [Theory]
    [InlineData(2, "creature")]
    [InlineData(4, "planeswalker")]
    [InlineData(4, "prevented")]
    [InlineData(2, "no targets")]
    [InlineData(4, "below")]
    [Validates(Dreadnought, 2)]
    public async Task DawnsireOnlyTriggersAtTen(int seats, string caseName)
    {
        using var game = Seats(seats);
        var ship = (Permanent)game.Place(game.Alice, Dreadnought);
        var target = (Permanent)game.Place(game.Bob, caseName == "planeswalker" ? "Narset, Parter of Veils" : Bear);
        if (caseName == "planeswalker") target.Counters.Add(CounterType.Loyalty, 5);
        var below = caseName == "below";
        await Station(game, ship, 10);
        var attacker = (Permanent)game.Place(game.Alice, Bear);
        if (below) Charge(ship, 9);
        if (caseName == "prevented")
            game.Services.Replacements.Register(TurnDamageShield.ToPlayerAndPermanents(game.Bob));
        Assert.False(ship.IsEffectivelyCreature());
        var damage = game.Record<DamageDealtEvent>();
        var asked = 0;
        game.Script(game.Alice).OtherTargets = request =>
        {
            asked++;
            Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
            Assert.Contains(target, request.LegalCandidates);
            Assert.DoesNotContain(game.Bob, request.LegalCandidates);
            return caseName == "no targets" ? [] : [target];
        };
        Attack(game, attacker);

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        Assert.Equal(below ? 0 : 1, asked);
        var hit = caseName is "creature" or "planeswalker";
        Assert.Equal(hit ? ZoneType.Graveyard : ZoneType.Battlefield, target.Zone);
        Assert.Equal(hit ? [100] : Array.Empty<int>(), damage
            .Where(eventData => eventData.SourceCard == ship && eventData.TargetCard == target).Select(eventData => eventData.Amount));
        Charge(ship, 19);
        Assert.False(ship.IsEffectivelyCreature());
        Charge(ship, 20);
        Assert.True(ship.HasEffectiveKeyword("Flying"));
        Assert.Equal((20, 20), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2, true, true)]
    [InlineData(4, true, true)]
    [InlineData(4, false, true)]
    [InlineData(4, false, false)]
    [Validates(Seedship, 3)]
    public async Task SeedshipOffersACreatureOnlyWhenStationed(int seats, bool accept, bool stationed = true)
    {
        using var game = Seats(seats);
        var ship = (Permanent)game.Place(game.Alice, Seedship);
        var creature = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        Charge(ship, 6);
        Assert.False(ship.IsEffectivelyCreature());
        await Station(game, ship, 7);
        Assert.True(ship.HasEffectiveKeyword("Flying"));
        Assert.Equal((4, 5), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));
        if (!stationed)
        {
            Charge(ship, 6);
            game.Services.Effects.Register(TypeEffects.AddType(ship, CardType.Creature, untilEndOfTurn: true));
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(ship, 4, 5));
        }
        var asked = 0;
        game.Script(game.Alice).QueueFromHand(choices =>
        {
            asked++;
            Assert.Same(creature, Assert.Single(choices));
            return accept ? creature : null;
        });
        Attack(game, ship);

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        Assert.Equal(stationed ? 1 : 0, asked);
        Assert.Equal(accept ? ZoneType.Battlefield : ZoneType.Hand, creature.Zone);
        Charge(ship, 6);
        Assert.False(ship.IsEffectivelyCreature());
        Assert.Empty(ship.Abilities.OfType<TriggeredAbility>());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Vessel, 4)]
    public async Task VesselPaysForArtifactsAndTriggersOnlyOnCasts(int seats)
    {
        using var game = Seats(seats);
        var ship = (Permanent)game.Place(game.Alice, Vessel);
        var stack = game.Record<StackObjectAddedEvent>();
        Charge(ship, 6);
        Assert.False(ship.IsEffectivelyCreature());

        // Mind Stone normally costs two. The unstationed vessel discounts it too.
        await CastStone(game, game.Alice);
        Assert.Empty(Borgs(game.Alice));
        await Station(game, ship, 7);
        Assert.True(ship.HasEffectiveKeyword("Flying"));
        Assert.Equal((5, 5), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));

        foreach (var foe in game.Players.Skip(1))
            game.Place(foe, "Ledger Shredder");
        game.Services.Replacements.Register(new TokenDoublerReplacement(intent => intent.Controller == game.Alice));
        await CastStone(game, game.Alice, beforeResolve: () =>
        {
            var spell = Assert.Single(game.Services.Stack.GetAll().OfType<Spell>());
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Alice);
            Charge(ship, 6); // The pending firing keeps its controller and effect (CR 113.7a).
        });

        Assert.Equal(2, Borgs(game.Alice).Count);
        Assert.All(Borgs(game.Alice), borg =>
        {
            Assert.Contains(CardType.Artifact, game.Services.Effects.EffectiveTypes(borg));
            Assert.Equal((1, 1), (borg.GetEffectivePower(), borg.GetEffectiveToughness()));
        });
        Assert.Equal(game.Players, stack.Select(e => e.StackObject).OfType<TriggeredAbility>().Select(t => t.Controller));

        await CastStone(game, game.Alice);
        Assert.Equal(2, Borgs(game.Alice).Count);
    }

    [Fact]
    public async Task TheCopiedVesselUsesItsOwnCountersAndItsCurrentController()
    {
        using var game = Seats(4);
        var original = (Permanent)game.Place(game.Alice, Vessel);
        Charge(original, 7);
        var copy = (Permanent)game.Place(game.Bob, "Mox Sapphire");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        Assert.Equal(0, copy.Counters.Count(CounterType.Charge));
        Assert.False(copy.IsEffectivelyCreature());
        game.SetTurn(game.Bob);
        await CastStone(game, game.Bob);
        Assert.Empty(Borgs(game.Bob));
        Charge(copy, 7);
        copy.ChangeController(game.Carol);
        game.SetTurn(game.Carol);
        await CastStone(game, game.Carol);
        Assert.Single(Borgs(game.Carol));
        Assert.Empty(Borgs(game.Bob));
        Assert.Empty(Borgs(game.Alice));

        await CastStone(game, game.Carol, () => _ = game.Game.ConcedeWhenNextChecked(game.Carol));
        Assert.Empty(Borgs(game.Carol));
    }

    [Fact]
    public async Task APendingStationTriggerSurvivesNestedForksWithoutTheSource()
    {
        using var game = Seats(4);
        var source = (Permanent)game.Place(game.Alice, Vessel);
        Charge(source, 7);
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);
        game.AddMana(game.Alice, "{C}");
        Assert.True(await game.CastAsync(game.Alice, stone));
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        game.Leave(source, ZoneType.Exile);

        var first = Fork(game.Game);
        var second = Fork(first.Game);
        foreach (var fork in new[] { second, first })
        {
            Assert.True(fork.State.IsComplete);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            Assert.Single(Borgs(fork.Game.Players[0]));
        }

        Assert.Empty(Borgs(game.Alice));
        await game.ResolveAsync();
        Assert.Single(Borgs(game.Alice));

        static SandboxGame Fork(Majik.Core.Game.Game live) =>
            SandboxGame.From(live.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void RepeatedBulkCrossingsReturnTheListenerCountToBaseline(int ships)
    {
        using var game = Seats(2);
        var sources = Enumerable.Range(0, ships).Select(_ => (Permanent)game.Place(game.Alice, Vessel)).ToArray();
        var before = game.Services.Triggers.RegisteredCount;
        for (var cycle = 0; cycle < 100; cycle++)
        {
            foreach (var source in sources) Charge(source, 8);
            Assert.Equal(before + ships, game.Services.Triggers.RegisteredCount);
            foreach (var source in sources) Charge(source, 5);
            Assert.Equal(before, game.Services.Triggers.RegisteredCount);
        }
    }

    private static List<Permanent> Borgs(Player player) =>
        [.. player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.Name == "Borg Token")];

    private static async Task CastStone(TestGame game, Player player, Action? beforeResolve = null)
    {
        var stone = game.Place(player, "Mind Stone", ZoneType.Hand);
        game.AddMana(player, "{C}");
        Assert.True(await game.CastAsync(player, stone));
        beforeResolve?.Invoke();
        await game.ResolveAsync();
        if (!player.HasLost) Assert.Equal(ZoneType.Battlefield, stone.Zone);
    }
}
