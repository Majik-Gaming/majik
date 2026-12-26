using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EventAmountTokensInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForkAndNestedForkCarryTheTokensCountWhileTheHitIsPending(bool stacked)
    {
        using var game = NewGame(4);
        var elsha = (Permanent)game.Place(game.Alice, Elsha);
        game.SetTurn(game.Alice);
        using (game.Game.EnterScope()) DamageFunnel.Deal(game.Players[3], 3, elsha, combat: true);
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        var fork = Fork(game.Game);
        var nested = Fork(fork.Game);
        foreach (var copy in new[] { nested, fork })
        {
            Assert.True(copy.State.IsComplete);
            var firing = Assert.IsType<TriggeredAbility>(stacked
                ? copy.Game.Services.Stack.Top : Assert.Single(copy.Game.Services.Triggers.WaitingOrDelayed));
            Assert.Same(copy.Game.Players[3], firing.TriggeringPlayer);
            Assert.Equal(3, firing.TriggeringAmount);
            using (copy.UncheckedDriver.Open()) await copy.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(3, Tokens(copy.Game.Players[0]).Length);
            Assert.Empty(Tokens(game.Alice));
        }

        await game.ResolveAsync();
        Assert.Equal(3, Tokens(game.Alice).Length);

        static SandboxGame Fork(Majik.Core.Game.Game from) => SandboxGame.From(from.Players, new GameRandom(65),
            _ => new ScriptedAgent { PlainAnswers = true }, from.Services.Stack, from.Services.TurnState, from.Services.Cards!);
    }

    [Fact]
    public async Task ACopyOfTheTokenInstructionKeepsTheAmountForItsNewController()
    {
        using var game = NewGame(4);
        var frame = TriggerProductGame.Frame(SelfHit, Monks);
        var modal = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef(Monks + ".", default, frame.Effect),
            new ModeDef("Draw a card.", default, new EffectDef.Draw(QuantityDef.Of(1)))));
        var card = CardDefinition.Creature("Fixture Monk Maker", "", 3, 3)
            .WithAbility(new TriggeredAbilityDef(frame.When, modal)).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(card, game.Alice));
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
            var copy = OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, game.Carol, game.Services.EventBus);
            Assert.Same(game.Carol, copy.Controller);
            Assert.Equal(3, copy.TriggeringAmount);
            return PriorityAction.Pass;
        });

        await Attack(game, source, game.Bob);

        Assert.Equal(3, Tokens(game.Alice).Length);
        Assert.Equal(3, Tokens(game.Carol).Length);
        Assert.Empty(Tokens(game.Bob));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(50)]
    public async Task OneHundredHitsSendTheFullCountToOneReplacementApiece(int amount)
    {
        const int hits = 100;
        using var game = NewGame(4);
        var elsha = (Permanent)game.Place(game.Alice, Elsha);
        game.SetTurn(game.Alice);
        var batches = new TakeOne();
        game.Services.Replacements.Register<TokenCreationIntent>(batches);
        using (game.Game.EnterScope())
        {
            game.Bob.GainLife(hits * amount);
            for (var hit = 0; hit < hits; hit++) DamageFunnel.Deal(game.Bob, amount, elsha, combat: true);
        }

        Assert.Equal(hits, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(Enumerable.Repeat(amount, hits), batches.ByHit);
        Assert.Equal(hits, Tokens(game.Alice).Length);
    }

    private sealed class TakeOne : IReplacementEffect<TokenCreationIntent>
    {
        public bool OneShot => false;
        public object? Tag => "TakeOne";

        internal List<int> ByHit { get; } = [];
        public bool Applies(TokenCreationIntent intent, IReadOnlyList<object> history) => true;

        public TokenCreationIntent Replace(TokenCreationIntent intent, IReadOnlyList<object> history)
        {
            ByHit.Add(intent.Count);
            return intent with { Count = 1 };
        }
    }
}
