using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using System.Text.Json;
using Majik.Core.Api.BotReplay;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 702.184a — station is "Tap another untapped creature you control: Put a number of charge counters on this
/// permanent equal to the tapped creature's power. Activate only as a sorcery." The ship is a test definition built with
/// <c>WithStation</c>; the creature symbols of real station cards are not read yet.
/// </summary>
public sealed class StationInAGameTests
{
    private const string Ship = "Station Fixture";

    private static CardDefinition ShipDefinition() =>
        CardDefinition.Artifact(Ship, "{2}").WithSubtypes(CardSubtype.Spacecraft).WithStation().Build();

    private static Permanent PlaceShip(TestGame game) =>
        (Permanent)game.Place(game.Alice, DefinitionBuild.Build(ShipDefinition(), game.Alice));

    private static ActivatedAbility Station(Permanent ship) => ship.Abilities.OfType<ActivatedAbility>().Single();

    private static int Charge(Permanent ship) => ship.Counters.Count(CounterType.Charge);

    private static AbilityRefDto? Offered(PromptDto p, ICard source) =>
        p.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == source.InstanceId);

    private static Func<PromptDto, GameCommand?> InMain(LiveTable t, params Func<PromptDto, GameCommand?>[] steps)
    {
        var next = 0;
        return p =>
        {
            if (next >= steps.Length || !t.AliceTurn || !t.IsMain || t.StackCount > 0
                || t.Facade.LiveStack.BeingCast.Count > 0) return null;
            return steps[next++](p);
        };
    }

    [Fact]
    public async Task Rule702_184a_TappingACreaturePutsChargeCountersEqualToItsPower()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Hill Giant"],
            Battlefield: ["Memnite", "Mountain", "Mountain", "Mountain", "Mountain"]), new Seat());
        var ship = (Permanent)DefinitionBuild.Build(ShipDefinition(), t.Alice);
        t.PlaceBuilt(t.Alice, ship);
        var giant = t.In(t.Alice, ZoneType.Hand, "Hill Giant");
        var offeredBefore = true;
        IReadOnlyList<Guid>? candidates = null;
        t.ChoiceAnswer = p =>
        {
            candidates = p.Candidates!.Select(c => c.InstanceId).ToList();
            return new ChoiceCommand(p.ChoiceView!.Kind, [giant.InstanceId]);
        };

        await t.RunAsync(InMain(t,
            p => { offeredBefore = Offered(p, ship) is not null; return LiveTable.Cast(giant); },
            p => new ActivateAbilityCommand(ship.InstanceId, Offered(p, ship)!.AbilityId)));

        t.Problems.Should().BeEmpty();
        offeredBefore.Should().BeTrue("Memnite can be tapped already");
        candidates.Should().BeEquivalentTo([giant.InstanceId, t.In(t.Alice, ZoneType.Battlefield, "Memnite").InstanceId], "not the ship");
        Charge(ship).Should().Be(3);
        ((Permanent)giant).IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task Rule702_184a_StationIsOfferedOnlyAsASorcery()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Grizzly Bears", "Mountain"]), new Seat());
        var ship = (Permanent)DefinitionBuild.Build(ShipDefinition(), t.Alice);
        t.PlaceBuilt(t.Alice, ship);
        var seen = new List<(string Where, bool Offered)>();
        var bolt = t.In(t.Alice, ZoneType.Hand, "Lightning Bolt");
        var cast = false;

        await t.RunAsync(p =>
        {
            if (p.LegalActions is null) return null;
            var offered = Offered(p, ship) is not null;
            var where = !t.AliceTurn ? "their turn" : t.StackCount > 0 ? "stack" : t.IsMain ? "main" : "other step";
            seen.Add((where, offered));
            if (cast || where != "main") return null;
            cast = true;
            return LiveTable.Cast(bolt);
        }, maxTurns: 2);

        t.Problems.Should().BeEmpty();
        seen.Should().Contain(("main", true));
        seen.Should().Contain(("stack", false)).And.NotContain(("stack", true));
        seen.Where(s => s.Where is "their turn" or "other step").Should().NotBeEmpty().And.OnlyContain(s => !s.Offered);
    }

    [Fact]
    public async Task Rule702_184a_ThePermanentItselfDoesNotPay()
    {
        using var game = new TestGame();
        var ship = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature(Ship, "{2}", 3, 3).WithStation().Build(), game.Alice));

        ship.IsEffectivelyCreature().Should().BeTrue();
        (await game.ActivateAsync(game.Alice, Station(ship))).Should().BeFalse("\"another\" creature");
    }

    [Fact]
    public async Task Rule602_2b_CancellingTheCreatureChoiceTapsNothing()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Hill Giant"]), new Seat());
        var ship = (Permanent)DefinitionBuild.Build(ShipDefinition(), t.Alice);
        t.PlaceBuilt(t.Alice, ship);
        t.CancelAt = p => p.ExpectedKinds.Contains(nameof(ChoiceCommand));
        var stacked = 0;
        var priorityKept = false;

        await t.RunAsync(InMain(t,
            p => new ActivateAbilityCommand(ship.InstanceId, Offered(p, ship)!.AbilityId),
            p => { stacked = t.StackCount; priorityKept = Offered(p, ship) is not null; return null; }));

        t.Problems.Should().BeEmpty();
        priorityKept.Should().BeTrue();
        stacked.Should().Be(0);
        t.Alice.Zones.Battlefield.GetCards().Cast<Permanent>().Should().OnlyContain(c => !c.IsTapped);
        Charge(ship).Should().Be(0);
    }

    [Fact]
    public async Task ARecordedStationActivationReplaysIntoTheSameGame()
    {
        const int seed = 7021;
        var records = new List<BotDecisionRecord>();
        string fingerprint;
        using (DeterministicIdScope.Push(new DeterministicIdSource(seed)))
        using (var live = new TestGame(seed: seed))
        {
            var (ship, giant) = Arrange(live);
            var bot = live.Script(live.Alice);
            bot.QueuePriority(new PriorityAction.ActivateAbility(Station(ship), []));
            bot.QueueChoice(_ => [giant]);
            live.SetAgent(live.Alice, new RecordingPlayerAgent(bot, record =>
            {
                records.Add(record);
                return Task.CompletedTask;
            }));
            await live.PlayOnAsync(live.Alice, turn: 1, lastTurn: 1);
            Charge(ship).Should().Be(3);
            fingerprint = Fingerprint(live);
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = new TestGame(seed: seed);
        var (replayedShip, replayedGiant) = Arrange(replay);
        var reader = new ScriptedPlayerAgent(JsonSerializer.Deserialize<BotDecisionRecord[]>(JsonSerializer.Serialize(records))!);
        replay.SetAgent(replay.Alice, reader);
        await replay.PlayOnAsync(replay.Alice, turn: 1, lastTurn: 1);

        Charge(replayedShip).Should().Be(3);
        replayedGiant.IsTapped.Should().BeTrue("the recorded creature pays again");
        reader.Consumed.Should().Be(records.Count);
        Fingerprint(replay).Should().Be(fingerprint);

        static (Permanent Ship, Permanent Giant) Arrange(TestGame game)
        {
            var ship = PlaceShip(game);
            game.Place(game.Alice, "Memnite");
            return (ship, (Permanent)game.Place(game.Alice, "Hill Giant"));
        }

        static string Fingerprint(TestGame game) => StateFingerprint.Of(game.Players, game.Services.Stack,
            game.Services.Triggers.PendingCount, includeStackIdentity: true);
    }

    // A ship, a Hill Giant and the station ability waiting on the stack.
    private static async Task<(Permanent Ship, Permanent Giant)> Announce(TestGame game)
    {
        var ship = PlaceShip(game);
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        (await game.ActivateAsync(game.Alice, Station(ship))).Should().BeTrue();
        giant.IsTapped.Should().BeTrue();
        return (ship, giant);
    }

    private static async Task Cast(TestGame game, string name, object target)
    {
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "WUBRGWUBRG");
        (await game.CastAsync(game.Alice, card, target)).Should().BeTrue($"{name} is cast");
    }

    [Fact]
    public async Task Rule608_2h_TheCountersAreThePowerAsTheAbilityResolves()
    {
        using var game = new TestGame();
        var (ship, giant) = await Announce(game);
        await Cast(game, "Giant Growth", giant);
        await game.ResolveAsync();

        Charge(ship).Should().Be(6);
    }

    [Fact]
    public async Task Rule113_7a_ACreatureThatLeftGivesItsLastPower()
    {
        using var game = new TestGame();
        var (ship, giant) = await Announce(game);
        await Cast(game, "Murder", giant);
        await Cast(game, "Giant Growth", giant);
        await game.ResolveAsync();

        giant.Zone.Should().Be(ZoneType.Graveyard);
        Charge(ship).Should().Be(6);
    }

    [Fact]
    public async Task Rule400_7_ACreatureThatReturnedIsAnotherObject()
    {
        using var game = new TestGame();
        var (ship, giant) = await Announce(game);
        await Cast(game, "Cloudshift", giant);
        await Cast(game, "Giant Growth", giant);
        await game.ResolveAsync();

        giant.Zone.Should().Be(ZoneType.Battlefield);
        giant.GetEffectivePower().Should().Be(3);
        Charge(ship).Should().Be(6, "the last power of the creature that was tapped");
    }

    [Theory]
    [InlineData("Steel Wall", 0)]
    [InlineData("Steel Wall", -1)]
    public async Task Rule107_1b_NoPowerPutsNoCounters(string creature, int power)
    {
        using var game = new TestGame();
        var ship = PlaceShip(game);
        var wall = (Permanent)game.Place(game.Alice, creature);
        var events = game.Record<CounterAddedEvent>();
        (await game.ActivateAsync(game.Alice, Station(ship))).Should().BeTrue();
        if (power < 0) await Cast(game, "Disfigure", wall);
        await game.ResolveAsync();

        wall.GetEffectivePower().Should().Be(power < 0 ? -2 : 0);
        Charge(ship).Should().Be(0);
        events.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Rule208_3_APermanentThatIsNoCreatureAnyMoreHasNoPower(bool itLeaves)
    {
        using var game = new TestGame();
        var (ship, giant) = await Announce(game);
        var land = (Permanent)game.Place(game.Alice, "Island");
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Creature)),
                new LayerPart.Type(TypeChange.Remove(types: [CardType.Creature]))), Layer.Type, land));
        giant.IsEffectivelyCreature().Should().BeFalse();
        if (itLeaves) game.Leave(giant, ZoneType.Graveyard);
        await game.ResolveAsync();

        Charge(ship).Should().Be(0);
    }

    [Fact]
    public async Task Rule400_7_NothingIsPutOnAShipThatLeftAndCameBack()
    {
        using var game = new TestGame();
        var (ship, _) = await Announce(game);
        game.Leave(ship, ZoneType.Exile);
        game.Enter(game.Alice, ship);
        await game.ResolveAsync();

        ship.Zone.Should().Be(ZoneType.Battlefield);
        Charge(ship).Should().Be(0);
    }

    [Fact]
    public async Task Rule608_2_TheNewControllerGetsTheCounters()
    {
        using var game = new TestGame();
        var (ship, _) = await Announce(game);
        var steal = CardDefinition.Instant("Fixture Theft", "{0}")
            .Spell(targets => targets.Target(new TargetSpec(Selector.Permanents(ObjectFilter.Any), 1, 1, new())), new EffectDef.GainControl(0))
            .Build();
        var card = game.Place(game.Bob, DefinitionBuild.Build(steal, game.Bob), ZoneType.Hand);
        (await game.CastAsync(game.Bob, card, ship)).Should().BeTrue();
        await game.ResolveAsync();

        ship.Controller.Should().BeSameAs(game.Bob);
        Charge(ship).Should().Be(3);
    }

    [Fact]
    public async Task Rule707_10_ACopyOfTheAbilityUsesTheSameCreature()
    {
        using var game = new TestGame();
        var (ship, giant) = await Announce(game);
        OntoTheStack.CopyActivation(game.Services.Stack, (StackActivation)game.Services.Stack.Top!, game.Alice, game.Services.EventBus);
        await Cast(game, "Giant Growth", giant);
        await game.ResolveAsync();

        Charge(ship).Should().Be(12, "the original and the copy each read the giant's power");
    }

    [Fact]
    public async Task Rule614_1_DoubledCountersAreDoubledOnce()
    {
        using var game = new TestGame();
        var ship = PlaceShip(game);
        game.Place(game.Alice, "Hill Giant");
        game.Place(game.Alice, "Doubling Season");
        var events = game.Record<CounterAddedEvent>();
        (await game.ActivateAsync(game.Alice, Station(ship))).Should().BeTrue();
        await game.ResolveAsync();

        Charge(ship).Should().Be(6);
        events.Should().ContainSingle().Which.Amount.Should().Be(6);
    }

    [Fact]
    public async Task Rule601_2h_EachReaderSeesOnlyItsOwnPayment()
    {
        var frame = new ActivatedAbilityDef(
            Seq.Of<CostDef>(new CostDef.TapPermanents(1, "creature", excludeSource: true), new CostDef.Sacrifice(ObjectFilter.Is(CardType.Creature), 1, "a creature")),
            default,
            new EffectDef.Together(Seq.Of<EffectDef>(
                new EffectDef.PutCountedCounters(new Affected.ThisObject(), CounterType.Charge, new QuantityDef.TappedCreaturePower()),
                new EffectDef.PutCountedCounters(new Affected.ThisObject(), CounterType.PlusOnePlusOne, new QuantityDef.SacrificedPower()))),
            TimingDef.Sorcery);
        using var game = new TestGame();
        var ship = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Artifact(Ship, "{2}").WithAbility(frame).Build(), game.Alice));
        game.Place(game.Alice, "Hill Giant");
        game.Place(game.Alice, "Grizzly Bears");
        (await game.ActivateAsync(game.Alice, Station(ship))).Should().BeTrue();
        await game.ResolveAsync();

        var paid = game.Alice.Zones.Graveyard.GetCards().Single().Name;
        var (tapped, sacrificed) = paid == "Grizzly Bears" ? (3, 2) : (2, 3);
        Charge(ship).Should().Be(tapped);
        ship.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(sacrificed);
    }
}
