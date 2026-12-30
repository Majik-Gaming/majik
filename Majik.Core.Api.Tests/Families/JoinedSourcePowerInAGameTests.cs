using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class JoinedSourcePowerInAGameTests
{
    private const string CastHead = "Whenever you cast an instant or sorcery spell";
    private const string CounterAndDamage = "put a +1/+1 counter on this creature. Then this creature deals damage equal to its power to target opponent";

    [Fact]
    public async Task MeasuresPowerAfterTheCounterReplacement()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = Source(game);
        game.Place(game.Alice, "Vorinclex, Monstrous Raider");
        game.SetTurn(game.Alice);

        await CastTriggeringInstant(game);
        await StackTrigger(game, game.Alice, game.Bob);
        var offer = game.Script(game.Alice).TargetRequestsSeen[^1];
        Assert.Equal((1, 1), (offer.MinTargets, offer.MaxTargets));
        Assert.Equal(game.Players.Skip(1).Cast<object>().ToHashSet(), offer.LegalCandidates.ToHashSet());
        await game.ResolveAsync();

        Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(15, game.Bob.LifeTotal);
        Assert.Equal(20, game.Carol.LifeTotal);
    }

    [Fact]
    public async Task ThePronounDealsTheSourcesPowerAfterAddingTheCounter()
    {
        using var game = new TestGame();
        var source = Source(game, words: "put a +1/+1 counter on this creature, then it deals damage equal to its power to any target");
        game.SetTurn(game.Alice);

        await CastTriggeringInstant(game);
        await StackTrigger(game, game.Alice, game.Bob);
        var damage = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();

        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
        var hit = Assert.Single(damage);
        Assert.Same(source, hit.SourceCard);
        Assert.Equal(4, hit.Amount);
        Assert.Equal(16, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false, false, false, false, 0, 1)]
    [InlineData(true, false, false, false, 4, 1)]
    [InlineData(true, false, false, true, 5, 2)]
    [InlineData(true, true, false, false, 0, 0)]
    [InlineData(true, false, true, false, 3, 0)]
    public async Task OneJoinedTargetCanBeLeftUnchosen(bool choose, bool targetLeaves, bool sourceLeaves,
        bool addsCounter, int expectedDamage, int expectedCounters)
    {
        using var game = new TestGame();
        var source = Source(game, toughness: 5,
            words: "put a +1/+1 counter on this creature, then it deals damage equal to its power to up to one target creature");
        var victim = game.Place(game.Bob, "Wall of Stone");
        if (addsCounter) game.Place(game.Alice, "Hardened Scales");
        game.SetTurn(game.Alice);
        await CastTriggeringInstant(game);
        game.Script(game.Alice).QueueTargets(choose ? [victim] : []);
        var hits = game.Record<DamageDealtEvent>();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(game.Alice));
        if (targetLeaves) game.Leave(victim, ZoneType.Exile);
        if (sourceLeaves) game.Leave(source, ZoneType.Exile);

        await game.ResolveAsync();

        Assert.Equal(expectedCounters, source.Counters.Count(CounterType.PlusOnePlusOne));
        if (expectedDamage == 0) Assert.Empty(hits);
        else
        {
            var hit = Assert.Single(hits);
            Assert.Same(source, hit.SourceCard);
            Assert.Same(victim, hit.TargetCard);
            Assert.Equal(expectedDamage, hit.Amount);
        }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public async Task TheCounterReplacementsFinishBeforeTheDamage(int firstReplacement, int counters)
    {
        using var game = new TestGame();
        var source = Source(game);
        game.Place(game.Alice, "Vorinclex, Monstrous Raider");
        game.Place(game.Bob, "Vorinclex, Monstrous Raider");
        game.SetTurn(game.Alice);
        await CastTriggeringInstant(game);
        await StackTrigger(game, game.Alice, game.Bob);
        game.Script(game.Alice).QueueReplacementOrder(firstReplacement);

        await game.ResolveAsync();

        Assert.Equal(counters, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(17 - counters, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task SourcesThatDieTogetherEachUseTheirOwnLastPower()
    {
        using var game = new TestGame();
        var small = Source(game, power: 3, toughness: 1);
        var large = Source(game, power: 5, toughness: 1);
        game.SetTurn(game.Alice);
        await CastTriggeringInstant(game);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        await StackTrigger(game, game.Alice, game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Cinderclasm", "1R");
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, small.Zone);
        Assert.Equal(ZoneType.Graveyard, large.Zone);
        Assert.Equal(3, Assert.Single(damage, hit => hit.SourceCard == small).Amount);
        Assert.Equal(5, Assert.Single(damage, hit => hit.SourceCard == large).Amount);
        Assert.Equal(12, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(-2)]
    [InlineData(-1)]
    public async Task ASourceWithNonpositivePowerDoesNotDealDamage(int power)
    {
        using var game = new TestGame();
        var source = Source(game, power);
        game.SetTurn(game.Alice);
        await CastTriggeringInstant(game);
        await StackTrigger(game, game.Alice, game.Bob);
        var damage = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        Assert.Empty(damage);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOldPowerIsUsedWhetherTheSourceLeavesBeforeOrAfterChoosingATarget(bool announced)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = Source(game);
        game.SetTurn(game.Alice);
        await CastTriggeringInstant(game);
        if (announced) await StackTrigger(game, game.Alice, game.Bob);
        game.Leave(source, ZoneType.Exile);
        if (!announced) await StackTrigger(game, game.Alice, game.Bob);
        var dealt = game.Record<DamageDealtEvent>();

        await game.ResolveAsync();

        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Same(source, Assert.Single(dealt).SourceCard);
    }

    [Fact]
    public async Task LosingTheOnlyTargetStopsBothStepsEvenWithOtherOpponents()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = Source(game);
        game.SetTurn(game.Alice);
        await CastTriggeringInstant(game);
        await StackTrigger(game, game.Alice, game.Bob);
        _ = game.Game.ConcedeWhenNextChecked(game.Bob);

        await game.ResolveAsync();

        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(20, game.Carol.LifeTotal);
        Assert.Equal(20, game.Players[3].LifeTotal);
    }

    [Fact]
    public async Task PendingTriggersKeepTheirControllerAndReadPowerAgain()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var source = Source(game);
        game.SetTurn(game.Alice);
        await CastTriggeringInstant(game);
        await StackTrigger(game, game.Alice, game.Bob);
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));

        await CastTriggeringInstant(game, game.Bob);
        await StackTrigger(game, game.Bob, game.Carol);
        await game.ResolveAsync();

        Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(15, game.Bob.LifeTotal);
        Assert.Equal(16, game.Carol.LifeTotal);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    public async Task AStackOfTriggersResolvesInANestedFork(int unrelatedPermanents)
    {
        using var game = new TestGame(new(Life: 10_000), new(Life: 10_000));
        var source = Source(game);
        for (var i = 0; i < unrelatedPermanents; i++) game.Place(game.Bob, "Forest");
        game.SetTurn(game.Alice);
        const int triggers = 100;
        for (var i = 0; i < triggers; i++)
        {
            await CastTriggeringInstant(game);
            await StackTrigger(game, game.Alice, game.Bob);
        }

        var fork = Fork(game.Players, game.Services.Stack, game.Services.TurnState);
        var nested = Fork(fork.Game.Players, fork.Game.Services.Stack, fork.Game.Services.TurnState);
        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);

        Assert.True(nested.State.IsComplete);
        Assert.Equal(10_000 - Enumerable.Range(4, triggers).Sum(), nested.State.Players[1].LifeTotal);
        Assert.Equal(10_000, fork.State.Players[1].LifeTotal);
        Assert.Equal(10_000, game.Bob.LifeTotal);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static SandboxGame Fork(IReadOnlyList<Player> players, Core.Stack.Stack stack, Core.Game.TurnState turn) =>
        SandboxGame.From(players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: stack, liveTurnState: turn, cardRepo: EmbeddedCardRepository.Shared);

    private static Permanent Source(TestGame game, int power = 3, int toughness = 3, string words = CounterAndDamage)
    {
        var definition = CardDefinition.Creature("Fixture Source", "", power, toughness)
            .WithAbility(TriggerProductGame.Frame(CastHead, words));
        return (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));
    }

    internal static async Task CastTriggeringInstant(TestGame game, Player? player = null)
    {
        var caster = player ?? game.Alice;
        var instant = CastSpells.Hold(game, caster, CastSpells.Kinds["an instant"].Match);
        await CastSpells.Cast(game, caster, instant);
    }

    internal static async Task<TriggeredAbility> StackTrigger(TestGame game, Player you, object target)
    {
        game.Script(you).QueueTargets([target]);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(you,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(you));
        var trigger = Assert.IsAssignableFrom<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(target, Assert.Single(trigger.ChosenTargets.SelectMany(targets => targets)));
        return trigger;
    }
}
