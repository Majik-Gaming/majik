using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The other durations of the same two nodes, combat already declared, copies, reversal and one shared start.</summary>
public sealed partial class WhileSourceRemainsInAGameTests
{
    private static DurationDef.Conditional WhileTapped => new(Seq.Of(
        new DurationCondition(DurationObject.Source, DurationState.Tapped)));

    private static DurationDef.Conditional WhileYours => new(Seq.Of(
        new DurationCondition(DurationObject.Source, DurationState.ControlledByYou)));

    private static EffectDef Stopping(DurationDef.Conditional lasts) => new EffectDef.Sequence(Seq.Of<EffectDef>(
        new EffectDef.LoseAllAbilities(new Affected.Target(0), lasts),
        new EffectDef.RestrictCombat(new Affected.Target(0),
            Seq.Of(CombatRestriction.CannotAttack, CombatRestriction.CannotBlock), lasts)));

    private static Permanent SourceOf(TestGame game, Player player, EffectDef effect, bool taps = false)
    {
        var source = game.Place(player, new Artifact("Stop source", "{1}"));
        new ActivatedAbilityDef(taps ? Seq.Of<CostDef>(new CostDef.TapSelf()) : Seq<CostDef>.Empty,
                Seq.Of(TargetSpec.Target("target permanent")), effect, TimingDef.AnyTime)
            .Materialize(new FrameBuildContext(source, new CardBuildContext(player, null, game.Services), 0));
        return source;
    }

    private static void Stopped(ContinuousEffectsService effects, Permanent target, bool stopped)
    {
        (target.Abilities.Count == 0).Should().Be(stopped);
        effects.HasRestriction(target, CombatRestriction.CannotAttack).Should().Be(stopped);
        effects.HasRestriction(target, CombatRestriction.CannotBlock).Should().Be(stopped);
    }

    [Fact]
    public async Task WhenTheSourceUntaps_BothPartsEndOnceAndTappingItAgainStartsNothing()
    {
        using var game = new TestGame();
        var source = SourceOf(game, game.Alice, Stopping(WhileTapped), taps: true);
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        await Take(game, game.Alice, source, warden);
        Stopped(game.Services.Effects, warden, true);

        Fx.Untap(source);
        Stopped(game.Services.Effects, warden, false);
        Fx.Tap(source, game.Alice);

        Stopped(game.Services.Effects, warden, false);
    }

    [Fact]
    public async Task WhenYouLoseTheSource_BothPartsEndOnceAndControlComingBackStartsNothing()
    {
        using var game = new TestGame(carol: new TestSeat());
        var source = SourceOf(game, game.Alice, Stopping(WhileYours));
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        await Take(game, game.Alice, source, warden);
        warden.ChangeController(game.Carol);
        Stopped(game.Services.Effects, warden, true);

        source.ChangeController(game.Bob);
        Stopped(game.Services.Effects, warden, false);
        source.ChangeController(game.Alice);

        Stopped(game.Services.Effects, warden, false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyOfTheAbility_AsksAboutItsOwnControllerAndTheSameSource(bool yours)
    {
        using var game = new TestGame(carol: new TestSeat());
        var source = SourceOf(game, game.Alice, Stopping(yours ? WhileYours : Remains));
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        (await Activate(game, game.Alice, source, warden)).Should().BeTrue();
        var original = (StackActivation)game.Services.Stack.Top!;
        OntoTheStack.CopyActivation(game.Services.Stack, original, game.Carol, game.Services.EventBus);
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack);

        // CR 707.10: the copy's "you" is Carol, who does not control the source.
        Stopped(game.Services.Effects, warden, !yours);
        await game.ResolveAsync();
        Stopped(game.Services.Effects, warden, true);
        game.Leave(source, ZoneType.Graveyard);
        Stopped(game.Services.Effects, warden, false);
    }

    [Fact]
    public async Task ASourceThatTargetsItself_StaysStoppedWithoutItsAbilityUntilItIsANewObject()
    {
        using var game = new TestGame();
        var source = Source(game, game.Alice);
        await Take(game, game.Alice, source, source);
        Taken(game, source, game.Alice);

        game.Leave(source, ZoneType.Exile);
        await game.EnterAsync(game.Alice, (Card)source);

        Restricted(game, source).Should().Be((false, false));
        game.Services.Effects.RegisteredEffects.OfType<DefinedEffect>().Should().NotContain(e => e.Condition != null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreaturesAlreadyInCombat_StayThereWhenItStartsAndWhenItEnds(bool blocker)
    {
        using var game = new TestGame();
        var source = SourceOf(game, game.Alice, Stopping(Remains));
        var attacker = (Permanent)game.Place(game.Bob, "Soul Warden");
        var defender = (Permanent)game.Place(game.Alice, "Soul Warden");
        game.SetTurn(game.Bob, Majik.Core.StateMachine.StepStateType.DeclareBlockers, turn: 4);
        var combat = LiveAttack.Declare(game.Bob, game.Alice, attacker);
        LiveAttack.Block(defender, attacker);
        var target = blocker ? defender : attacker;

        await Take(game, game.Alice, source, target);
        Stopped(game.Services.Effects, target, true);
        combat.IsAttackingOrBlocking(target).Should().BeTrue("CR 506.4: a restriction removes nothing from combat");
        game.Leave(source, ZoneType.Graveyard);

        combat.IsAttackingOrBlocking(target).Should().BeTrue();
        Stopped(game.Services.Effects, target, false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFork_AsksAboutItsOwnSourceAndItsOwnYou(bool tapped)
    {
        using var game = new TestGame(carol: new TestSeat(), dave: new TestSeat());
        var source = SourceOf(game, game.Alice, Stopping(tapped ? WhileTapped : WhileYours), taps: tapped);
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        await Take(game, game.Alice, source, warden);

        var copy = GameStateCloner.Clone(game.Players);
        var nested = GameStateCloner.Clone(copy.Players);
        foreach (var fork in new[] { nested, copy })
        {
            var forkSource = (Permanent)fork.CardMap[source.InstanceId];
            var forkWarden = (Permanent)fork.CardMap[warden.InstanceId];
            Stopped(fork.Effects!, forkWarden, true);
            if (tapped) Fx.Untap(forkSource);
            else forkSource.ChangeController(forkWarden.Controller!);
            Stopped(fork.Effects!, forkWarden, false);
            Stopped(game.Services.Effects, warden, true);
        }

        if (tapped) Fx.Untap(source);
        else source.ChangeController(game.Bob);
        Stopped(game.Services.Effects, warden, false);
    }

    /// <summary>CR 734.1: the source is sacrificed for an activation that fails, so neither part ever ended.</summary>
    [Fact]
    public async Task PartsThatEndedWithASacrificeTakenBack_GoOnAndEndAsTheyWould()
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Disenchant"], Battlefield: ["Plains", "Plains", "Banishing Light", "Grizzly Bears"]),
            new Seat(Battlefield: ["Soul Warden"]), new Seat(), new Seat());
        var keeper = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Banishing Light");
        var disenchant = table.In(table.Alice, ZoneType.Hand, "Disenchant");
        var bears = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var warden = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Soul Warden");
        table.PreferTargets.Add(keeper.InstanceId);
        var ability = new ActivatedAbility(bears, table.Alice,
            costs: [AdditionalCost.Sacrifice(keeper), AdditionalCost.Tap(keeper)]);
        bears.AddAbility(ability);
        var effects = table.Facade.Game.Services.Effects;
        var checks = 0;

        await table.RunAsync(table.InMain(
            () =>
            {
                effects.Register(AbilityEffects.LoseAllWhile(warden, keeper, table.Alice, Remains));
                effects.Register(RuleEffects.CantWhile(CombatRestriction.CannotAttack, warden, keeper, table.Alice, Remains));
                effects.Register(RuleEffects.CantWhile(CombatRestriction.CannotBlock, warden, keeper, table.Alice, Remains));
                Stopped(effects, warden, true);
                checks++;
                return new ActivateAbilityCommand(bears.InstanceId, ability.Id);
            },
            () =>
            {
                keeper.Zone.Should().Be(ZoneType.Battlefield);
                Stopped(effects, warden, true);
                checks++;
                return LiveTable.Cast(disenchant);
            }));

        table.Problems.Should().BeEmpty();
        checks.Should().Be(2);
        keeper.Zone.Should().Be(ZoneType.Graveyard);
        Stopped(effects, warden, false);
    }

    /// <summary>All three parts registered as one change: each asks whether it can start on the same board, and nothing is
    /// seen between them (CR 611.2b).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThreePartsRegisteredAsOneChange_StartTogetherOrNotAtAll(bool sourceLeft)
    {
        using var game = new TestGame();
        var source = SourceOf(game, game.Alice, new AsOneChange(Taking));
        var warden = (Permanent)game.Place(game.Bob, "Soul Warden");
        (await Activate(game, game.Alice, source, warden)).Should().BeTrue();
        if (sourceLeft) game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        if (sourceLeft)
        {
            Free(game, warden, game.Bob);
            return;
        }

        Taken(game, warden, game.Alice);
        game.Leave(source, ZoneType.Graveyard);
        Free(game, warden, game.Bob);
    }

    private sealed record AsOneChange(EffectDef Parts) : EffectDef
    {
        internal override async ValueTask Resolve(EffectContext context)
        {
            using var change = ((Permanent)context.Target(0)!).ActiveEffects!.ChangeTogether();
            await Parts.Resolve(context);
        }
    }
}
