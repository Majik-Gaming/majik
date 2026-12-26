using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatDamageDrawInAGameTests
{
    private const string Fear = "Fear of Failed Tests";
    private const string Draw = "draw that many cards";
    private const string SelfHit = "Whenever this creature deals combat damage to a player";

    [Fact]
    public async Task FearDrawsTheDamageLeftAfterPrevention()
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, Fear);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, 2, 0));
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
        var draws = game.Record<CardDrawnEvent>();

        await Attack(game, source, game.Bob);

        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(4, draws.Count);
        Assert.All(draws, draw => Assert.Same(game.Alice, draw.Player));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DifferentCombatStepsKeepTheirOwnAmountsWhenTheSourceChangesControl(bool removeAfterSecondHit)
    {
        using var game = NewGame(4);
        var source = (Permanent)game.Place(game.Alice, Fear);
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(source, "Double strike"));
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        var defender = game.Players[3];
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Equal(1, firing.TriggeringAmount);
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, 2, 0));
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.Equal(2, drawn.Count); // The turn's draw and the first-strike hit's draw.
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Equal(4, firing.TriggeringAmount);
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
            if (removeAfterSecondHit) game.Leave(source, ZoneType.Exile);
            game.Game.Leave(defender, LeaveReason.Conceded);
            return PriorityAction.Pass;
        });

        await Attack(game, source, defender);

        Assert.Equal(2, firings.Count);
        Assert.Equal(6, drawn.Count);
        Assert.All(drawn, draw => Assert.Same(game.Alice, draw.Player));
    }

    [Fact]
    public async Task InfectDamageStillSuppliesTheAmountWhenNoLifeIsLost()
    {
        using var game = NewGame();
        var source = (Permanent)game.Place(game.Alice, Fear);
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(source, "Infect"));

        await Attack(game, source, game.Bob);

        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(2, game.Bob.PoisonCounters);
        Assert.Equal(3, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData("fully prevented")]
    [InlineData("planeswalker")]
    [InlineData("battle")]
    [InlineData("noncombat")]
    public async Task OnlyPositiveCombatDamageToAPlayerTriggers(string miss)
    {
        using var game = NewGame(4);
        var source = (Permanent)game.Place(game.Alice, Fear);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var hits = game.Record<CombatDamageDealtEvent>();
        if (miss == "noncombat")
        {
            using (game.Game.EnterScope()) Fx.DealDamageFrom(source, game.Bob, 2);
            await game.ResolveAsync();
            Assert.Equal(18, game.Bob.LifeTotal);
            Assert.Empty(hits);
        }
        else
        {
            object target = game.Bob;
            if (miss == "fully prevented")
                game.Services.Replacements.Register(new PreventAllCombatDamageShield());
            else if (miss == "planeswalker")
                target = game.Place(game.Bob, "Jace Beleren");
            else
            {
                game.Script(game.Carol).QueueChoice(_ => [game.Bob]);
                target = await game.EnterAsync(game.Carol, "Invasion of Gobakhan");
                await game.ResolveAsync();
            }

            await Attack(game, source, target);
            if (miss == "fully prevented") Assert.Empty(hits);
            else Assert.Same(target, Assert.Single(hits, hit => hit.Source == source).Target);
            Assert.Equal(20, game.Bob.LifeTotal);
        }
        Assert.DoesNotContain(firings, e => e.Ability.Source == source);
    }

    [Fact]
    public async Task WatchedHitsGiveSeparateOptionalChoicesWithDifferentAmounts()
    {
        using var game = NewGame(4);
        var frame = TriggerProductGame.Frame("Whenever a creature you control deals combat damage to a player", "you may " + Draw);
        var definition = CardDefinition.Creature("Fixture Watcher", "", 7, 7).WithAbility(frame).Build();
        game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Hill Giant");
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Players[3])]));
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(17, game.Players[3].LifeTotal);
        Assert.Equal(new int?[] { 2, 3 }, firings.Select(e => Assert.IsType<TriggeredAbility>(e.Ability).TriggeringAmount).Order());
        Assert.Equal(6, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForkAndNestedForkResolveTheSamePendingHit(bool stacked)
    {
        using var game = NewGame(4);
        var source = (Permanent)game.Place(game.Alice, Fear);
        game.SetTurn(game.Alice);
        using (game.Game.EnterScope()) DamageFunnel.Deal(game.Players[3], 3, source, combat: true);
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        foreach (var copy in new[] { nested, fork })
        {
            Assert.True(copy.State.IsComplete);
            var firing = Assert.IsType<TriggeredAbility>(stacked
                ? copy.Game.Services.Stack.Top : Assert.Single(copy.Game.Services.Triggers.WaitingOrDelayed));
            Assert.Equal(3, firing.TriggeringAmount);
            Assert.Same(copy.Game.Players[3], firing.TriggeringPlayer);
            using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(3, copy.Game.Players[0].Zones.Hand.Count);
            Assert.Empty(game.Alice.Zones.Hand.GetCards());
        }
        await game.ResolveAsync();
        Assert.Equal(3, game.Alice.Zones.Hand.Count);

        static SandboxGame Fork(Majik.Core.Game.Game from) => SandboxGame.From(from.Players, new GameRandom(19),
            _ => new ScriptedAgent { PlainAnswers = true }, from.Services.Stack, from.Services.TurnState, from.Services.Cards!);
    }

    [Theory]
    [InlineData("When this creature enters", Draw)]
    [InlineData("When this creature enters", "you may " + Draw)]
    [InlineData("When this creature enters", Draw + ", then discard a card")]
    [InlineData("When this creature enters", "you may pay {1}. If you do, " + Draw)]
    [InlineData("Whenever one or more creatures you control deal combat damage to a player", Draw)]
    [InlineData("Whenever you cast a creature spell", Draw)]
    [InlineData(SelfHit, "draw X cards")]
    [InlineData(SelfHit, "you may pay {X}. If you do, draw that many cards")]
    [InlineData(SelfHit, "draw that many cards for each creature you control")]
    public void OnlyAnIndividualHitSuppliesTheDrawAmount(string head, string words) =>
        Assert.Null(TriggerProductGame.TryFrame(head, words));

    [Fact]
    public void CachingTheInstructionKeepsTheEventsAmountInScope()
    {
        using var readings = LineReadingCache.Enter();
        Assert.Null(TriggerProductGame.TryFrame("When this creature enters", Draw));
        Assert.NotNull(TriggerProductGame.TryFrame(SelfHit, Draw));
        Assert.Null(TriggerProductGame.TryFrame("When this creature enters", Draw));
    }

    [Fact]
    public async Task TheLineProofFailsIfTheHitDrawIsRemoved()
    {
        using var scene = new Scene();
        var words = TriggeredWords.Of("Whenever ~ deals combat damage to a player, draw that many cards.");
        var frame = TriggerProductGame.Frame(SelfHit, Draw);
        var withoutDraw = new TriggeredAbilityDef(frame.When, new EffectDef.Draw(QuantityDef.Of(0)));

        await Assert.ThrowsAsync<Xunit.Sdk.EqualException>(() => TriggeredLineProof.Play(scene.Game, words, withoutDraw));
    }

    [Theory]
    [InlineData(Draw)]
    [InlineData("you may " + Draw)]
    [InlineData(Draw + ", then discard a card")]
    [InlineData("you may pay {1}. If you do, " + Draw)]
    public void RenderingAndSourceWritingRejectAnUnrelatedProducer(string words)
    {
        var frame = TriggerProductGame.Frame(SelfHit, words);
        Assert.True(TriggerProductGame.Allowed(frame));
        var invalid = new TriggeredAbilityDef(new TriggerDef.EntersSelf("this creature"), frame.Effect) { Optional = frame.Optional };
        var renderer = Grammar.Engine.Start(TriggeredLineFamily.Host("this creature"));
        Assert.Throws<InvalidOperationException>(() => renderer.Render(NodeKind.Ability, invalid));
        Assert.Null(TriggeredLineFamily.SourceOf(invalid, new DefinitionSourceWriter("Fixture Source")));
        Assert.Null(Grammar.Engine.Start(null).Read<EffectDef>(NodeKind.Effect, new Phrase(Draw)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(50)]
    public async Task OneHundredHitsKeepOneCountEach(int amount)
    {
        const int hits = 100;
        using var game = new TestGame(alice: new(Deck: Enumerable.Repeat("Forest", hits * amount).ToArray()),
            carol: new(), dave: new());
        var source = (Permanent)game.Place(game.Alice, Fear);
        game.SetTurn(game.Alice);
        using (game.Game.EnterScope())
        {
            game.Bob.GainLife(hits * amount);
            for (var hit = 0; hit < hits; hit++) DamageFunnel.Deal(game.Bob, amount, source, combat: true);
        }

        Assert.Equal(hits, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(hits * amount, game.Alice.Zones.Hand.Count);
        Assert.Empty(game.Alice.Zones.Library.GetCards());
    }

    private static TestGame NewGame(int seats = 2) =>
        new(alice: new(Deck: ScenarioKit.Library), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static Task Attack(TestGame game, Permanent source, object target)
    {
        source.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, target)]));
        return game.RunTurnAsync(game.Alice);
    }
}
