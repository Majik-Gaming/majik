using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Combat;

public sealed partial class GoadTests
{
    private static readonly CounterType Duty = new("duty");

    private static ActivatedAbility Instruction(Permanent source, IEffect effect, params TargetRequest[] targets)
    {
        var ability = new ActivatedAbility(source, source.Controller!, effects: [effect], targetRequests: targets);
        source.AddAbility(ability);
        return ability;
    }

    private static async Task ResolveGoad(TestGame table, Permanent source, Permanent victim,
        DurationDef duration, Player? namedController = null)
    {
        var goad = new GoadEffect(duration);
        var ability = Instruction(source, Effect.WithContext("goad the selected creature", context =>
            Assert.Same(victim, Assert.Single(goad.Apply(context, [victim], namedController)))));
        table.SetTurn(source.Controller!);
        Assert.True(await table.ActivateAsync(source.Controller!, ability));
        await table.ResolveAsync();
    }

    [Fact]
    public async Task ResolutionUsesTheLegalTargetsAndTheControllerOfEachCopy()
    {
        using var table = Table(4);
        var (a, b, c, d) = (table.Alice, table.Bob, table.Carol, table.Game.PlayersAsSetUp[3]);
        var source = Ready(table, b);
        var blinked = Ready(table, a);
        var survivor = Ready(table, a);
        var ability = Instruction(source, new GoadEffect(DurationDef.UntilYourNextTurn),
            new("target creature", 1, 1, [blinked]), new("target creature", 1, 1, [survivor]));
        table.SetTurn(b);
        Assert.True(await table.ActivateAsync(b, ability, blinked, survivor));

        table.Services.Zones.MoveCardTo(source, ZoneType.Graveyard);
        table.Services.Zones.MoveCardTo(blinked, ZoneType.Exile);
        table.Services.Zones.MoveCardTo(blinked, ZoneType.Battlefield);
        OntoTheStack.CopyActivation(table.Services.Stack, (StackActivation)table.Services.Stack.Top!, d, table.Services.EventBus);
        await table.ResolveAsync();

        var judge = Request(table.Game, a, blinked, survivor);
        Assert.Equal(0, judge.RequirementsObeyed(blinked, c));
        Assert.Equal(3, judge.RequirementsObeyed(survivor, b));
        Assert.Equal(3, judge.RequirementsObeyed(survivor, d));
        Assert.Equal(4, judge.RequirementsObeyed(survivor, c));
        await Fight(table, survivor, c);
    }

    [Fact]
    public async Task PermanentGoadPersistsThroughTheNextTurnAndAbilityLossButIsNotCopied()
    {
        using var table = Table();
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var source = Ready(table, b);
        var victim = Ready(table, a);
        table.Services.Effects.Register(AbilityEffects.Grant(victim, "Flying"));
        Assert.True(victim.HasEffectiveKeyword("Flying"));
        await ResolveGoad(table, source, victim, DurationDef.Indefinite);
        var copy = TokenFactory.CreateCopies(victim, a, 1, table.Services.Zones).Single();
        table.Services.Effects.Register(AbilityEffects.LoseAll(victim));
        Assert.False(victim.HasEffectiveKeyword("Flying"));

        await table.RunTurnAsync(b);

        var judge = Request(table.Game, a, victim, copy);
        Assert.Equal(0, judge.RequirementsObeyed(copy, c));
        Assert.Equal(2, judge.RequirementsObeyed(victim, c));
        await Fight(table, victim, c);
    }

    [Fact]
    public async Task BatchGoadReportsOnlyNewEligibleObjectsAndDoesNotRefreshAnOrdinaryGoad()
    {
        using var table = Table();
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var source = Ready(table, b);
        var ordinary = Ready(table, a);
        var lasting = Ready(table, a);
        var artifact = table.Place(a, new Artifact("Test artifact", ""));
        Assert.True(table.Game.Goad(b, ordinary));
        var goad = new GoadEffect(DurationDef.Indefinite);
        var ability = Instruction(source, Effect.WithContext("goad selected objects", context =>
            Assert.Same(lasting, Assert.Single(goad.Apply(context, [ordinary, artifact, lasting, lasting])))));
        table.SetTurn(b);
        Assert.True(await table.ActivateAsync(b, ability));
        await table.ResolveAsync();

        Assert.Equal(2, table.Services.AttackRestrictions.RequirementCount);
        await table.RunTurnAsync(b);

        var judge = Request(table.Game, a, ordinary, lasting);
        Assert.Equal(0, judge.RequirementsObeyed(ordinary, c));
        Assert.Equal(2, judge.RequirementsObeyed(lasting, c));
        Assert.Equal(2, table.Services.AttackRestrictions.RequirementCount);
        await Fight(table, lasting, c);
    }

    [Fact]
    public async Task AConditionalGoadDoesNotStartIfTheSourceBlinkInterruptedItBeforeResolution()
    {
        using var table = Table();
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var source = Ready(table, b);
        var victim = Ready(table, a);
        var ability = Instruction(source, new GoadEffect(
            new DurationDef.Conditional([new(DurationObject.Source, DurationState.OnBattlefield)])),
            new TargetRequest("target creature", 1, 1, [victim]));
        table.SetTurn(b);
        Assert.True(await table.ActivateAsync(b, ability, victim));
        table.Services.Zones.MoveCardTo(source, ZoneType.Exile);
        table.Services.Zones.MoveCardTo(source, ZoneType.Battlefield);

        await table.ResolveAsync();

        Assert.Equal(0, Request(table.Game, a, victim).RequirementsObeyed(victim, c));
    }

    [Fact]
    public async Task ASourceControlPeriodInterruptedWhileTheAbilityIsOnTheStackCannotStartAGoad()
    {
        using var table = Table();
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var source = Ready(table, b);
        var victim = Ready(table, a);
        var ability = Instruction(source, new GoadEffect(
            new DurationDef.Conditional([new(DurationObject.Source, DurationState.ControlledByYou)])),
            new TargetRequest("target creature", 1, 1, [victim]));
        table.SetTurn(b);
        Assert.True(await table.ActivateAsync(b, ability, victim));
        source.ChangeController(c);
        source.ChangeController(b);

        await table.ResolveAsync();

        Assert.Equal(0, Request(table.Game, a, victim).RequirementsObeyed(victim, c));
    }

    // CR 611.2b, 707.10: "you" in another player's copy is that player, and only their own period of control counts.
    [Theory]
    [InlineData("never", false)]
    [InlineData("before the copy", true)]
    [InlineData("after the copy", true)]
    [InlineData("before the copy, then lost and regained", false)]
    public async Task ACopysControlDurationFollowsItsOwnControllersPeriod(string gained, bool starts)
    {
        using var table = Table(4);
        var (a, b, c, d) = (table.Alice, table.Bob, table.Carol, table.Game.PlayersAsSetUp[3]);
        var source = Ready(table, b);
        var victim = Ready(table, a);
        var ability = Instruction(source, new GoadEffect(
            new DurationDef.Conditional([new(DurationObject.Source, DurationState.ControlledByYou)])),
            new TargetRequest("target creature", 1, 1, [victim]));
        table.SetTurn(b);
        Assert.True(await table.ActivateAsync(b, ability, victim));
        if (gained.StartsWith("before the copy", StringComparison.Ordinal)) source.ChangeController(d);
        OntoTheStack.CopyActivation(table.Services.Stack, (StackActivation)table.Services.Stack.Top!, d, table.Services.EventBus);
        if (gained == "after the copy") source.ChangeController(d);
        if (gained.EndsWith("regained", StringComparison.Ordinal))
        {
            source.ChangeController(b);
            source.ChangeController(d);
        }

        await table.ResolveAsync();

        // The original is Bob's: it starts only where Bob never lost the source.
        Assert.Equal(gained == "never", table.Game.IsGoadedBy(b, victim));
        Assert.Equal(starts, table.Game.IsGoadedBy(d, victim));
    }

    [Theory]
    [InlineData(DurationObject.Source, DurationState.OnBattlefield)]
    [InlineData(DurationObject.Source, DurationState.ControlledByYou)]
    [InlineData(DurationObject.Affected, DurationState.ControlledByNamedPlayer)]
    [InlineData(DurationObject.Affected, DurationState.HasCounter)]
    public async Task InterruptedDurationStaysEndedWhenItsConditionReturns(DurationObject on, DurationState term)
    {
        using var table = Table();
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var source = Ready(table, b);
        var victim = Ready(table, a);
        var duration = new DurationDef.Conditional([new(on, term) { Counter = Duty }]);
        victim.Counters.Add(Duty, 2);
        await ResolveGoad(table, source, victim, duration, a);
        var judge = Request(table.Game, a, victim);
        Assert.Equal(2, judge.RequirementsObeyed(victim, c));

        switch (term)
        {
            case DurationState.OnBattlefield:
                table.Services.Zones.MoveCardTo(source, ZoneType.Exile);
                table.Services.Zones.MoveCardTo(source, ZoneType.Battlefield);
                break;
            case DurationState.ControlledByYou:
                source.ChangeController(c);
                source.ChangeController(b);
                break;
            case DurationState.ControlledByNamedPlayer:
                victim.ChangeController(c);
                victim.ChangeController(a);
                break;
            case DurationState.HasCounter:
                Fx.RemoveCounter(victim, Duty);
                Assert.Equal(2, judge.RequirementsObeyed(victim, c));
                Fx.RemoveCounter(victim, Duty);
                victim.Counters.Add(Duty);
                break;
        }

        Assert.Equal(0, judge.RequirementsObeyed(victim, c));
        await Fight(table, victim, null);
    }

    [Fact]
    public async Task RemovalCountsEachAffectedObjectOnceAndClearsEveryResolvedDuration()
    {
        using var table = Table(4);
        var (a, b, c, d) = (table.Alice, table.Bob, table.Carol, table.Game.PlayersAsSetUp[3]);
        var source = Ready(table, b);
        var victim = Ready(table, a);
        var other = Ready(table, a);
        await ResolveGoad(table, source, victim,
            new DurationDef.Conditional([new(DurationObject.Source, DurationState.OnBattlefield)]));
        await ResolveGoad(table, Ready(table, c), victim, DurationDef.Indefinite);
        Assert.True(table.Game.Goad(d, victim));
        var judge = Request(table.Game, a, victim);
        Assert.Equal(5, judge.RequirementsObeyed(victim, c));
        var goad = new GoadEffect(DurationDef.Indefinite);
        var removal = Instruction(source, Effect.WithContext("clear resolved goad", context =>
        {
            Assert.Empty(goad.Apply(context, [victim]));
            Assert.Same(victim, Assert.Single(GoadEffect.RemoveResolved(context, [victim, other, victim])));
        }));
        Assert.True(await table.ActivateAsync(b, removal));
        await table.ResolveAsync();

        Assert.Equal(0, judge.RequirementsObeyed(victim, c));
        Assert.Equal(0, table.Services.AttackRestrictions.RequirementCount);
        await Fight(table, victim, null);
    }

    [Fact]
    public async Task ReversingCounterPaymentRestoresTheDurationThenALaterPaymentEndsIt()
    {
        using var table = Table();
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var victim = Ready(table, a);
        victim.Counters.Add(Duty);
        await ResolveGoad(table, Ready(table, b), victim,
            new DurationDef.Conditional([new(DurationObject.Affected, DurationState.HasCounter) { Counter = Duty }]));
        var source = Ready(table, a);
        var cost = AdditionalCost.RemoveCounters(victim, Duty, 1);
        var tapAndSacrifice = new ActivatedAbility(source, a,
            costs: [cost, AdditionalCost.Sacrifice(source), AdditionalCost.Tap(source)]);
        source.AddAbility(tapAndSacrifice);
        table.SetTurn(a);
        var judge = Request(table.Game, a, victim);
        var removals = table.Record<CountersRemovedEvent>();

        Assert.False(await table.ActivateAsync(a, tapAndSacrifice));
        Assert.Single(removals);
        Assert.Equal(1, victim.Counters.Count(Duty));
        Assert.Equal(2, judge.RequirementsObeyed(victim, c));

        var succeeds = new ActivatedAbility(source, a, costs: [cost]);
        source.AddAbility(succeeds);
        Assert.True(await table.ActivateAsync(a, succeeds));
        await table.ResolveAsync();
        Assert.Equal(0, victim.Counters.Count(Duty));
        Assert.Equal(0, judge.RequirementsObeyed(victim, c));
        await Fight(table, victim, null);
    }

    [Fact]
    public async Task ForkKeepsTheDurationOnItsOwnSourceAndRetiresItIndependently()
    {
        using var table = Table(4, seatingSeed: 3);
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var source = Ready(table, b);
        var victim = Ready(table, a);
        await ResolveGoad(table, source, victim,
            new DurationDef.Conditional([new(DurationObject.Source, DurationState.ControlledByYou)]));
        var fork = SandboxGame.From(table.Players, new Majik.Core.Random.GameRandom(1), _ => new DeterministicBotAgent(),
            cardRepo: table.Services.Cards);
        var forkCreature = (Permanent)fork.State.CardMap[victim.InstanceId];
        var forkSource = (Permanent)fork.State.CardMap[source.InstanceId];
        var forkDefender = fork.State.PlayerFor(c);
        var judge = Request(fork.Game, fork.State.PlayerFor(a), forkCreature);

        Assert.Equal(2, judge.RequirementsObeyed(forkCreature, forkDefender));
        forkSource.ChangeController(forkDefender);
        forkSource.ChangeController(fork.State.PlayerFor(b));
        Assert.Equal(0, judge.RequirementsObeyed(forkCreature, forkDefender));
        Assert.Equal(2, Request(table.Game, a, victim).RequirementsObeyed(victim, c));
        await Fight(table, victim, table.Game.PlayersAsSetUp[3]);
    }

    [Fact]
    public async Task TurningTheAffectedObjectFaceUpDoesNotInterruptItsDuration()
    {
        using var table = new TestGame(bob: new(Deck: ["Forest"]), carol: new());
        var (a, b, c) = (table.Alice, table.Bob, table.Carol);
        var original = table.Place(a, new Creature("Test creature", "", 2, 2), ZoneType.Library);
        var victim = ManifestEffect.Resolve(a, table.Services.Zones)!;
        victim.Counters.Add(Duty);
        await ResolveGoad(table, Ready(table, b), victim,
            new DurationDef.Conditional([new(DurationObject.Affected, DurationState.HasCounter) { Counter = Duty }]));

        Assert.Same(original, victim.TryTurnFaceUp(table.Services.Zones));
        var judge = Request(table.Game, a, original);
        Assert.Equal(2, judge.RequirementsObeyed(original, c));
        Fx.RemoveCounter(original, Duty);
        Assert.Equal(0, judge.RequirementsObeyed(original, c));
    }

    [Fact(Skip = "Blocked by Majik-Gaming/majik#5326")]
    public void PhaseOutAndBackKeepsTheObjectButDoesNotDelayGoadExpiry() =>
        throw new NotSupportedException("This case needs battlefield phasing.");
}
