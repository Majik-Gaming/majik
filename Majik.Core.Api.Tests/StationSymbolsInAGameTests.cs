using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 722 — station symbols: while a permanent has N or more charge counters it has the abilities under "N+", and
/// with a power/toughness box it is also a creature with that base power and toughness (CR 722.2a, 722.2b). The ship
/// is a test definition: 2+ "Other creatures you control get +1/+1", 5+ flying and a 4/4 creature.
/// </summary>
public sealed class StationSymbolsInAGameTests
{
    private const string Ship = "Station Symbol Fixture";

    private static AbilityDef Anthem => new AbilityDef.Static(ContinuousEffectDef.Of(
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.Other),
        new LayerPart.PtModify(PtFormula.Of(1, 1))));

    private static CardDefinition Definition(params (int Counters, StationCreature? Creature, AbilityDef[] Abilities)[] symbols)
    {
        var builder = CardDefinition.Artifact(Ship, "{2}").WithSubtypes(CardSubtype.Spacecraft);
        foreach (var (counters, creature, abilities) in symbols) builder.WithStationSymbol(counters, creature, abilities);
        return builder.Build();
    }

    private static CardDefinition Standard() => Definition(
        (2, null, [Anthem]), (5, new StationCreature(4, 4), [new AbilityDef.Keyword("Flying")]));

    private static Permanent Put(TestGame game, CardDefinition definition, Players.Player? owner = null) =>
        (Permanent)game.Place(owner ?? game.Alice, DefinitionBuild.Build(definition, owner ?? game.Alice));

    private static Permanent Bears(TestGame game) => (Permanent)game.Place(game.Alice, "Grizzly Bears");

    private static void Charge(Permanent ship, int count)
    {
        var now = ship.Counters.Count(CounterType.Charge);
        if (count > now) ship.Counters.Add(CounterType.Charge, count - now);
        else if (count < now) ship.Counters.Remove(CounterType.Charge, now - count);
    }

    private static (bool Creature, int? Power, int? Toughness, bool Flying) Read(TestGame game, Permanent ship) =>
        (ship.IsEffectivelyCreature(),
            ship.IsEffectivelyCreature() ? ship.GetEffectivePower() : null,
            ship.IsEffectivelyCreature() ? ship.GetEffectiveToughness() : null,
            ship.HasEffectiveKeyword("Flying"));

    private static (int?, int?) Size(Permanent creature) => (creature.GetEffectivePower(), creature.GetEffectiveToughness());

    // No creature: an earlier one would otherwise silence a later one (CR 613.8).
    private static Permanent Silencer(TestGame game) => (Permanent)game.Place(game.Bob, "Mox Sapphire");

    private static void SilenceCreatures(TestGame game, Permanent source) =>
        game.Services.Effects.Register(AbilityEffects.PermanentsLoseAll(source, ObjectFilter.Is(CardType.Creature)));

    // ── Plan tests 14 to 19: the abilities and the creature come and go with the counters ──

    [Fact]
    public void Rule722_2a_TheCreaturePartAndItsAbilitiesComeAndGoWithTheCounters()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());

        Charge(ship, 4);
        Read(game, ship).Should().Be((false, (int?)null, (int?)null, false));
        Charge(ship, 5);
        Read(game, ship).Should().Be((true, (int?)4, (int?)4, true));
        game.Services.Effects.EffectiveTypes(ship).Contains(CardType.Artifact).Should().BeTrue("the creature part only adds a type (CR 722.2b)");
        Charge(ship, 4);
        Read(game, ship).Should().Be((false, (int?)null, (int?)null, false));
    }

    [Fact]
    public void Rule722_2a_ALowerSymbolStaysOnAboveTheNextOne()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        var bears = Bears(game);

        Charge(ship, 1);
        Size(bears).Should().Be((2, 2));
        Charge(ship, 2);
        Size(bears).Should().Be((3, 3));
        Charge(ship, 5);
        Size(bears).Should().Be((3, 3));
        Size(ship).Should().Be((4, 4), "\"other\" creatures");
        Charge(ship, 1);
        Size(bears).Should().Be((2, 2));
    }

    [Fact]
    public async Task Rule701_34_ProliferatingPastTheNumberMakesItACreature()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        Charge(ship, 4);
        game.Script(game.Alice).QueueChoice(_ => [ship]);
        game.AddMana(game.Alice, "2U");
        var progress = game.Place(game.Alice, "Steady Progress", ZoneType.Hand);

        (await game.CastAsync(game.Alice, progress)).Should().BeTrue();
        await game.ResolveAsync();

        Read(game, ship).Should().Be((true, (int?)4, (int?)4, true));
    }

    [Fact]
    public void Rule122_5_CountersMovedAwayEndTheCreature()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        var other = Put(game, Standard());
        Charge(ship, 5);

        ship.Counters.Remove(CounterType.Charge, 5);
        other.Counters.Add(CounterType.Charge, 5);

        ship.IsEffectivelyCreature().Should().BeFalse();
        other.IsEffectivelyCreature().Should().BeTrue();
    }

    [Fact]
    public async Task Rule603_2_ATriggerSymbolSeesWhatTheSameResolutionDoesAfterItsNumberIsPassed()
    {
        using var game = new TestGame();
        var ship = Put(game, Definition((3, null,
            [new TriggeredAbilityDef(TriggerDef.ObjectEnters.Landfall, new EffectDef.GainLife(new QuantityDef.Fixed(2)))])));
        var land = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var spell = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.PushSpell(game.Alice, spell,
            Effect.WithContext("charge", _ => ship.Counters.Add(CounterType.Charge, 3)),
            Effect.WithContext("land", _ => game.Services.Zones.MoveCard(land, ZoneType.Hand, ZoneType.Battlefield, game.Alice)));

        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(22);
    }

    [Fact]
    public async Task Rule113_7a_ATriggerOfASymbolStillResolvesAfterTheCountersDrop()
    {
        using var game = new TestGame();
        var ship = Put(game, Definition((3, null,
            [new TriggeredAbilityDef(TriggerDef.ObjectEnters.Landfall, new EffectDef.GainLife(new QuantityDef.Fixed(2)))])));
        Charge(ship, 3);
        game.Enter(game.Alice, "Mountain");
        Charge(ship, 0);

        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(22);
        game.Enter(game.Alice, "Mountain");
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22, "the ship no longer has the ability");
    }

    [Fact]
    public async Task AnActivatedAbilityUnderASymbolIsOfferedOnlyAtItsNumber()
    {
        using var game = new TestGame();
        var ship = Put(game, Definition((3, null,
            [new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}")), default,
                new EffectDef.GainLife(new QuantityDef.Fixed(2)), TimingDef.AnyTime)])));

        ship.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
        Charge(ship, 3);
        var activation = ship.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, activation)).Should().BeTrue();
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(22);
        Charge(ship, 2);
        ship.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
    }

    // ── Plan tests 20 to 23: layers ──

    [Fact]
    public void Rule613_6_AbilitiesLostLaterLeaveAOneOneArtifactCreature()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        var bears = Bears(game);
        Charge(ship, 5);

        SilenceCreatures(game, Silencer(game));
        game.Services.Effects.Register(PtEffects.BecomesPt(ship, 1, 1));

        Read(game, ship).Should().Be((true, (int?)1, (int?)1, false));
        game.Services.Effects.EffectiveTypes(ship).Contains(CardType.Artifact).Should().BeTrue();
        Size(bears).Should().Be((2, 2), "the 2+ bonus is lost");
    }

    [Fact]
    public void Rule613_7_AbilitiesLostEarlierAreGivenAgainByTheCreatureSymbol()
    {
        using var game = new TestGame();
        var silencer = Silencer(game);
        SilenceCreatures(game, silencer);
        var ship = Put(game, Standard());
        var bears = Bears(game);
        Charge(ship, 5);

        Read(game, ship).Should().Be((true, (int?)4, (int?)4, true));
        Size(bears).Should().Be((2, 2), "the 2+ ability is layer 6 alone, so it is gone");
    }

    [Fact]
    public void Rule613_8_AShipThatIsNotACreatureKeepsWhatItHas()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        var bears = Bears(game);
        Charge(ship, 2);

        SilenceCreatures(game, Silencer(game));

        ship.IsEffectivelyCreature().Should().BeFalse();
        Size(bears).Should().Be((3, 3));
    }

    [Fact]
    public void Rule613_4_ALaterSetValueAndCountersApplyToTheCreature()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        Charge(ship, 5);

        game.Services.Effects.Register(PtEffects.BecomesPt(ship, 2, 2));
        ship.Counters.Add(CounterType.PlusOnePlusOne, 1);

        Size(ship).Should().Be((3, 3));
    }

    /// <summary>The layer engine's view reads the same board as the game does, whichever came first: the creature
    /// symbol's abilities started in layer 4 (CR 613.6).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rule613_6_TheLayerViewAgreesWithTheGame(bool lostEarlier)
    {
        using var game = new TestGame();
        if (lostEarlier) SilenceCreatures(game, Silencer(game));
        var ship = Put(game, Definition((2, null, [Anthem]), (5, new StationCreature(4, 4), [Anthem, new AbilityDef.Keyword("Flying")])));
        var bears = Bears(game);

        foreach (var counters in new[] { 0, 2, 5, 4, 5 })
        {
            Charge(ship, counters);
            LayerShadow.Compare(game.Game).Should().BeEmpty($"{counters} counters");
        }
        Read(game, ship).Should().Be((true, (int?)4, (int?)4, true));
        Size(bears).Should().Be(lostEarlier ? (3, 3) : (4, 4));

        SilenceCreatures(game, Silencer(game));
        LayerShadow.Compare(game.Game).Should().BeEmpty();
        Read(game, ship).Should().Be((true, (int?)4, (int?)4, false));
        Size(bears).Should().Be((2, 2));
    }

    [Fact]
    public void Rule613_8_AnEffectOnNoncreatureArtifactsLeavesTheCreatureAlone()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        Put(game, CardDefinition.Enchantment("Animator Fixture", "{2}").WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardType.Artifact) & !ObjectFilter.Is(CardType.Creature)),
            new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])), new LayerPart.PtSet(PtFormula.Of(3, 3))))).Build());

        Charge(ship, 4);
        Read(game, ship).Should().Be((true, (int?)3, (int?)3, false));
        Charge(ship, 5);
        Read(game, ship).Should().Be((true, (int?)4, (int?)4, true), "it was a creature before that effect looked (CR 613.8)");
    }

    // ── Combat, entering and leaving ──

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task Rule506_4_AnAttackingShipThatLosesItsCountersLeavesCombat(int seats, bool removed)
    {
        var bob = new Seat(Battlefield: ["Vampire Hexmage"]);
        var table = seats == 2 ? LiveTable.Create(new Seat(), bob) : LiveTable.Create(new Seat(), bob, new Seat(), new Seat());
        using var live = table.Facade;
        var ship = (Permanent)DefinitionBuild.Build(Standard(), table.Alice);
        table.PlaceBuilt(table.Alice, ship);
        ship.Counters.Add(CounterType.Charge, 5);
        table.Attack.Add(ship.InstanceId);
        var hexmage = table.In(table.Bob, ZoneType.Battlefield, "Vampire Hexmage");
        var (attacked, activated, attacking) = (false, false, false);

        await table.RunAsync(_ => null, prompt =>
        {
            if (live.CurrentPhase != StepStateType.DeclareAttackers || live.Game.Combat is not { } combat) return null;
            attacking = combat.IsAttacking(ship);
            attacked |= attacking;
            if (!removed || activated) return null;
            activated = true;
            table.TargetOrder.Enqueue(ship.InstanceId);
            return new ActivateAbilityCommand(hexmage.InstanceId,
                prompt.LegalActions!.ActivatableAbilities.First(a => a.PermanentInstanceId == hexmage.InstanceId).AbilityId);
        });

        table.Problems.Should().BeEmpty();
        attacked.Should().BeTrue();
        attacking.Should().Be(!removed);
        live.Seats.Sum(player => player.LifeTotal).Should().Be(20 * seats - (removed ? 0 : 4));
    }

    [Fact]
    public async Task Rule302_6_AShipThatCameThisTurnCannotAttackAsACreature()
    {
        var table = LiveTable.Create(new Seat(), new Seat());
        using var live = table.Facade;
        var ship = (Permanent)DefinitionBuild.Build(Standard(), table.Alice);
        table.PlaceBuilt(table.Alice, ship);
        ship.Counters.Add(CounterType.Charge, 5);
        table.Attack.Add(ship.InstanceId);

        await table.RunAsync(_ =>
        {
            if (live.CurrentPhase == StepStateType.PreCombatMain) ship.HasSummoningSickness = true;
            return null;
        });

        table.Problems.Should().BeEmpty();
        ship.IsEffectivelyCreature().Should().BeTrue();
        table.Bob.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(3, true, 22)]
    [InlineData(3, false, 22)]
    [InlineData(2, true, 20)]
    public async Task Rule603_10a_ALeavesTriggerUnderASymbolLooksBack(int counters, bool creature, int life)
    {
        using var game = new TestGame();
        var ship = Put(game, Definition((3, creature ? new StationCreature(4, 4) : null,
            [new TriggeredAbilityDef(new TriggerDef.LeavesSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(2)))])));
        Charge(ship, counters);

        game.Leave(ship, ZoneType.Graveyard);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(life);
    }

    [Fact]
    public async Task Rule603_6a_AShipThatEntersWithItsCountersEntersAsACreature()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Soul Warden");
        var ship = DefinitionBuild.Build(Standard(), game.Alice);
        game.Services.Replacements.Register(new EntersWithCountersReplacement(ship, CounterType.Charge, 5));

        game.Enter(game.Alice, ship);
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(21);
    }

    // ── Plan tests 24 to 30: copies and other zones ──

    [Fact]
    public void Rule707_2_ACopyOfAChargedShipHasTheSymbolsAndNoCounters()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        Charge(ship, 6);
        var bears = Bears(game);

        game.Services.Effects.Register(CopyEffects.RegisterCopy(game.Services.Effects, bears, ship));

        bears.IsEffectivelyCreature().Should().BeFalse();
        bears.Counters.Count(CounterType.Charge).Should().Be(0);
        Charge(bears, 5);
        Read(game, bears).Should().Be((true, (int?)5, (int?)5, true), "4/4, and the first ship's 2+ bonus on it");
        Size(ship).Should().Be((5, 5), "the copy's own 2+ bonus");
    }

    [Fact]
    public async Task Rule707_2_AShipThatCopiesAnotherArtifactHasItsSymbolsAgainAfterwards()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        var other = (Permanent)game.Place(game.Alice, "Mox Sapphire");
        Charge(ship, 6);

        CopyEffects.RegisterCopy(game.Services.Effects, ship, other, expiresAtEndOfTurn: true);

        ship.IsEffectivelyCreature().Should().BeFalse();
        ship.HasEffectiveKeyword("Flying").Should().BeFalse();
        await game.BeginStepAsync(StepStateType.Cleanup);
        game.Services.Effects.ExpireEndOfTurn();
        Read(game, ship).Should().Be((true, (int?)4, (int?)4, true));
    }

    [Theory]
    [InlineData(ZoneType.Hand)]
    [InlineData(ZoneType.Library)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Exile)]
    public void Rule722_2c_AStationCardHasNoPowerOrToughnessOffTheBattlefield(ZoneType zone)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(Standard(), game.Alice), zone);
        var sweeper = (Permanent)game.Place(game.Alice, "Wurmwall Sweeper", zone);

        foreach (var each in new[] { card, sweeper })
        {
            each.PrintedPowerToughness.Should().BeNull();
            (each is Creature).Should().BeFalse();
            each.CardTypes.Should().NotContain(CardType.Creature);
        }
    }

    [Fact]
    public async Task Rule603_10a_ADyingShipIsSeenAsTheCreatureItWas()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        Charge(ship, 5);
        var before = ship.Ref;

        game.Leave(ship, ZoneType.Graveyard);

        var last = game.Game.CurrentOrLastKnown(before)!;
        last.Power.Should().Be(4);
        last.Toughness.Should().Be(4);
        ship.IsEffectivelyCreature().Should().BeFalse();
        ship.PrintedPowerToughness.Should().BeNull();
        await game.ResolveAsync();
    }

    [Fact]
    public void Rule704_5g_DamageOnAShipThatStopsBeingACreatureDoesNotDestroyIt()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        Charge(ship, 5);
        ship.MarkDamage(4);
        Charge(ship, 4);

        game.CheckStateBasedActions();

        ship.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public void Rule305_7_APlanetMadeAMountainLosesItsSymbol()
    {
        using var game = new TestGame();
        var planet = CardDefinition.Land("Station Planet Fixture").WithSubtypes(CardSubtype.Planet)
            .WithStationSymbol(12, null, [new AbilityDef.Keyword("Hexproof")]).Build();
        var land = Put(game, planet);
        Charge(land, 12);
        land.HasEffectiveKeyword("Hexproof").Should().BeTrue();

        game.Place(game.Bob, "Blood Moon");

        land.HasEffectiveKeyword("Hexproof").Should().BeFalse();
        land.IsEffectivelyCreature().Should().BeFalse();
    }

    [Fact]
    public async Task Rule704_5m_ACreatureAuraLeavesAShipThatStopsBeingACreature()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        Charge(ship, 5);
        game.Script(game.Alice).QueueTargets([ship]);
        game.AddMana(game.Alice, "W1");
        var pacifism = (Permanent)game.Place(game.Alice, "Pacifism", ZoneType.Hand);
        (await game.CastAsync(game.Alice, pacifism)).Should().BeTrue();
        await game.ResolveAsync();
        pacifism.AttachedTo.Should().Be(ship);

        Charge(ship, 4);
        await game.ResolveAsync();

        pacifism.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public void Rule110_2_ControlChangesKeepTheCountersAndTheAbilities()
    {
        using var game = new TestGame(carol: new());
        var ship = Put(game, Standard());
        var alices = Bears(game);
        var carols = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        Charge(ship, 5);

        game.Services.Effects.Register(ControlEffects.Gain(ship, game.Carol));

        Read(game, ship).Should().Be((true, (int?)4, (int?)4, true));
        Size(alices).Should().Be((2, 2));
        Size(carols).Should().Be((3, 3));
    }

    [Fact]
    public void Rule613_6_AStaticAbilityUnderTheCreatureSymbolFollowsTheCreatureThroughLostAbilities()
    {
        using var game = new TestGame();
        SilenceCreatures(game, Silencer(game));
        var ship = Put(game, Definition((5, new StationCreature(4, 4), [Anthem])));
        var bears = Bears(game);
        Charge(ship, 5);

        Size(bears).Should().Be((3, 3), "the ability is given after the abilities are lost (CR 613.7)");

        SilenceCreatures(game, Silencer(game));
        Size(bears).Should().Be((2, 2));
        Size(ship).Should().Be((4, 4));
    }

    [Fact]
    public void Rule722_2b_TheCreatureSymbolNeedNotBeTheHighestOne()
    {
        using var game = new TestGame();
        var definition = Definition((4, new StationCreature(6, 6), []), (8, null, [new AbilityDef.Keyword("Flying")]));
        var ship = Put(game, definition);

        Charge(ship, 4);
        Read(game, ship).Should().Be((true, (int?)6, (int?)6, false));
        Charge(ship, 8);
        Read(game, ship).Should().Be((true, (int?)6, (int?)6, true));

        SilenceCreatures(game, Silencer(game));
        Read(game, ship).Should().Be((true, (int?)6, (int?)6, false), "8+ is a layer 6 ability of its own");
    }

    [Fact]
    public async Task AForkThatPassesTheNumberMakesOnlyItsOwnShipACreature()
    {
        using var game = new TestGame();
        var ship = Put(game, Standard());
        Charge(ship, 4);
        var script = new ScriptedAgent { PlainAnswers = true };

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => script,
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var forked = (Permanent)fork.Game.PlayersAsSetUp[0].Zones.Battlefield.GetCards().Single(c => c.InstanceId == ship.InstanceId);
        using (fork.UncheckedDriver.Open())
        {
            forked.Counters.Add(CounterType.Charge, 1);
            forked.IsEffectivelyCreature().Should().BeTrue();
            forked.HasEffectiveKeyword("Flying").Should().BeTrue();
        }

        ship.IsEffectivelyCreature().Should().BeFalse();
        ship.HasEffectiveKeyword("Flying").Should().BeFalse();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task ASaveOfAGameWithAStationedShipReplaysToTheSameBoard()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(1));
        var (table, ship) = Position();
        using var live = table.Facade;
        var progress = table.In(table.Alice, ZoneType.Hand, "Steady Progress");
        GameSnapshot? saved = null;
        var cast = false;
        table.ChoiceAnswer = p => p.Label?.StartsWith("Proliferate", StringComparison.Ordinal) == true
            ? new ChoiceCommand(p.ChoiceView!.Kind, [ship.InstanceId]) : null;
        await table.RunAsync(p =>
        {
            if (!table.AliceTurn || !table.IsMain || table.StackCount > 0) return null;
            if (!cast) { cast = true; return LiveTable.Cast(progress); }
            saved ??= live.SaveSnapshot();
            return null;
        });
        table.Problems.Should().BeEmpty();
        var expected = Board(live);
        expected.Should().Be((true, 4, 4, true, 5));

        using var again = DeterministicIdScope.Push(new DeterministicIdSource(1));
        var input = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved!))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(input, () => Position().Table.Facade,
            host => host.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        Board(replay).Should().Be(expected);

        static (LiveTable Table, Permanent Ship) Position()
        {
            var table = LiveTable.Create(new Seat(Hand: ["Steady Progress"], Battlefield: ["Island", "Island", "Island"]), new Seat());
            table.KeepOpeningHands = true;
            var ship = (Permanent)DefinitionBuild.Build(Standard(), table.Alice);
            table.PlaceBuilt(table.Alice, ship);
            ship.Counters.Add(CounterType.Charge, 4);
            return (table, ship);
        }

        static (bool, int?, int?, bool, int) Board(GameFacade game)
        {
            var ship = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == Ship);
            return (ship.IsEffectivelyCreature(), ship.GetEffectivePower(), ship.GetEffectiveToughness(),
                ship.HasEffectiveKeyword("Flying"), ship.Counters.Count(CounterType.Charge));
        }
    }
}
