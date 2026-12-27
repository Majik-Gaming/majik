using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData.Defined.Generated;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class NamedPlayerCountersInAGameTests
{
    private const string Hit = "Whenever this creature deals combat damage to a player";
    internal const string Counters = "put a +1/+1 counter on it for each land that player controls";

    [Fact]
    public async Task CountsOnlyTheHitPlayersLandsAtResolution()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var source = Source(game);
        var damaged = game.Players[3];
        game.Place(damaged, "Forest");
        game.Place(game.Alice, "Mountain");
        game.Place(game.Bob, "Island");
        game.Place(game.Carol, "Swamp");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, damaged)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            ((Permanent)game.Place(damaged, "Forest")).Tap();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(18, damaged.LifeTotal);
        Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory, InlineData(false), InlineData(true), SecondEffectCase]
    public async Task ARedirectedHitCountsTheNewRecipientsBoardEvenAfterTheyLeave(bool printed)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var source = printed ? (Permanent)game.Place(game.Alice, PlanetKiller.CardName)
            : Source(game, words: Counters.Replace("land", "artifact", StringComparison.Ordinal));
        source.ClearSummoningSickness();
        var countedCard = printed ? "Forest" : "Sol Ring";
        var damaged = game.Players[3];
        game.Place(damaged, countedCard);
        var declaredDefender = game.Bob;
        game.Place(declaredDefender, "Island");
        game.Services.Replacements.Register(Redirect(declaredDefender, damaged));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        SandboxGame? fork = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(damaged, firing.TriggeringPlayer);
            var second = (Permanent)game.Place(game.Carol, countedCard);
            game.Services.Effects.Register(ControlEffects.Gain(second, damaged));
            game.Game.Leave(damaged, LeaveReason.Conceded);
            fork = SandboxGame.From(game.Players, new GameRandom(21), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(printed ? 11 : 18, damaged.LifeTotal);
        Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));
        var copy = Assert.IsType<SandboxGame>(fork);
        Assert.True(copy.State.IsComplete);
        Assert.Same(copy.Game.Players[3], Assert.IsType<TriggeredAbility>(copy.Game.Services.Stack.Top).TriggeringPlayer);
        var forkSource = Assert.IsAssignableFrom<Permanent>(copy.Game.TryGet(source.Ref));
        Assert.Equal(0, forkSource.Counters.Count(CounterType.PlusOnePlusOne));
        // Canonicalization runs on an undriven copy, before a driver installs its decision caches.
        var (canonical, _) = GameBuilder.BuildCopy(copy.Game.Players, copy.Game.Services.Stack,
            copy.Game.Services.TurnState, copy.Game.Services.Cards);
        var canonicalSource = Assert.IsAssignableFrom<Permanent>(canonical.TryGet(source.Ref));
        SeatCanonicalForm.Apply(canonical);
        var canonicalDriver = canonical.Drive(canonical.Players.ToDictionary(player => player,
            _ => (IPlayerAgent)new ScriptedAgent { PlainAnswers = true }), new GameRandom(81));
        using (canonicalDriver.Open()) await canonicalDriver.PriorityRoundAsync();
        Assert.Equal(2, canonicalSource.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, forkSource.Counters.Count(CounterType.PlusOnePlusOne));
        using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(2, forkSource.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(100, false)]
    [InlineData(100, true)]
    public async Task OneCounterBatchUsesTheCountOnceAndCannotReachANewObject(int lands, bool blink)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var source = Source(game);
        game.Place(game.Alice, "Doubling Season");
        for (var i = 0; i < lands; i++) game.Place(game.Bob, "Forest");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        var original = source.Ref;
        var batches = game.Record<CounterAddedEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            if (blink)
            {
                game.Leave(source, ZoneType.Exile);
                using (game.Game.EnterScope())
                    game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            }
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Single(firings, firing => ReferenceEquals(firing.Ability.Source, source));
        Assert.Equal(blink ? 0 : 2 * lands, source.Counters.Count(CounterType.PlusOnePlusOne));
        if (blink || lands == 0) Assert.DoesNotContain(batches, batch => batch.Target == source);
        else Assert.Equal(2 * lands, Assert.Single(batches, batch => batch.Target == source).Amount);
        if (blink) Assert.NotEqual(original, source.Ref);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData("Whenever this creature deals combat damage to an opponent", "that opponent")]
    [InlineData("Whenever this creature attacks", "the attacked player")]
    [InlineData("At the beginning of each upkeep", "the player whose turn it is")]
    public async Task OtherNamedSeatsUseTheSameUntappedLandNoun(string trigger, string reference)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), carol: new(), dave: new());
        const string beginning = "put a +1/+1 counter on this creature for each untapped land ";
        var source = Source(game, trigger, beginning + reference + " controls");
        game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Island");
        game.Place(game.Bob, "Forest");
        ((Permanent)game.Place(game.Bob, "Forest")).Tap();
        game.Place(game.Carol, "Mountain");
        game.Place(game.Carol, "Mountain");
        game.Place(game.Carol, "Mountain");

        if (reference == "the player whose turn it is")
        {
            game.SetTurn(game.Bob);
            await game.BeginStepAsync(StepStateType.Upkeep);
        }
        else
        {
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
            await game.RunTurnAsync(game.Alice);
        }

        Assert.Equal(1, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static LambdaReplacement<DamageIntent> Redirect(Player from, Player to) =>
        new((intent, _) => ReferenceEquals(intent.TargetPlayer, from), (intent, _) => intent with { TargetPlayer = to });

    private static Permanent Source(TestGame game, string trigger = Hit, string words = Counters)
    {
        var definition = CardDefinition.Creature("Fixture", "", 2, 2)
            .WithAbility(TriggerProductGame.Frame(trigger, words)).Build();
        var source = (Permanent)game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        source.ClearSummoningSickness();
        return source;
    }
}
