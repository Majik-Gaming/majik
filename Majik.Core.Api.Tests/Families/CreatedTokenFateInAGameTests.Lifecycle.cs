using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CreatedTokenFateInAGameTests
{
    [Theory]
    [InlineData(TokenFateAction.Exile, false)]
    [InlineData(TokenFateAction.Exile, true)]
    [InlineData(TokenFateAction.Sacrifice, false)]
    [InlineData(TokenFateAction.Sacrifice, true)]
    public async Task ANewCombatEndBatchWaitsForTheNextCombatAndChecksObjectsWhenItResolves(TokenFateAction action, bool counter)
    {
        using var game = TableWithDeck(4);
        var you = game.Alice;
        var other = game.Bob;
        var batch = MakeBatch(3, action, TokenFateTiming.EndOfCombat);
        var source = PlaceTrigger(game, StepStateType.EndOfCombat, batch);
        game.SetTurn(you, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        var original = Tokens(game);
        Assert.Equal(3, original.Length);
        var delayed = Assert.Single(Waiting(game));
        Assert.Same(source, delayed.Source);
        Assert.Same(you, delayed.Controller);

        game.Leave(source, ZoneType.Graveyard);
        game.Services.Effects.Register(ControlEffects.Gain(original[0], other));
        await ScenarioKit.Cast(game, other, "Cackling Counterpart", "1UU", original[0]);
        await game.ResolveAsync();
        var copy = Assert.Single(Tokens(game), token => !original.Contains(token));
        game.SetTurn(other, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.End);
        Assert.All(original, token => Assert.True(token.IsPresentOnBattlefield));
        var moves = game.Record<CardMovedEvent>();
        var stifle = game.Place(other, "Stifle", ZoneType.Hand);
        if (counter)
        {
            game.Script(other).QueuePriorityAt(StepStateType.EndOfCombat, _ =>
            {
                var firing = Assert.IsType<DelayedTriggeredAbility>(game.Services.Stack.Top);
                Assert.Same(you, firing.Controller);
                Assert.Same(source, firing.Source);
                game.AddMana(other, "U");
                game.Script(other).QueueTargets([firing]);
                return new PriorityAction.CastSpell(stifle, []);
            });
        }

        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.True(copy.IsPresentOnBattlefield);
        Assert.Equal(counter || action == TokenFateAction.Sacrifice, original[0].IsPresentOnBattlefield);
        Assert.All(original.Skip(1), token => Assert.Equal(counter, token.IsPresentOnBattlefield));
        Assert.Equal(counter ? 0 : action == TokenFateAction.Exile ? 3 : 2, moves.Count(move => move.Card is Permanent moved && original.Contains(moved)
            && move.ToZone == (action == TokenFateAction.Exile ? ZoneType.Exile : ZoneType.Graveyard)));
        Assert.Empty(Waiting(game));
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Assert.True(copy.IsPresentOnBattlefield);
        if (counter) Assert.All(original, token => Assert.True(token.IsPresentOnBattlefield));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task OneRegistrationAndOneMoveBatchForEveryEntrant(int count)
    {
        using var game = TableWithDeck(2);
        game.SetTurn(game.Alice);
        PlaceTrigger(game, StepStateType.BeginningOfCombat, MakeBatch(count, TokenFateAction.Sacrifice, TokenFateTiming.NextEndStep));
        var moves = game.Record<CardsMovedTogetherEvent>();
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Assert.Equal(count, Tokens(game).Length);
        Assert.Equal(count, Assert.Single(Waiting(game)).About.Named.Count);
        await game.BeginStepAsync(StepStateType.End);
        var result = Assert.Single(moves, move => move.Moves.Moves.Any(item => item.ToZone == ZoneType.Graveyard));
        Assert.Equal(count, result.Moves.Moves.Count(item => item.ToZone == ZoneType.Graveyard));
        Assert.Empty(Tokens(game));
        Assert.Empty(Waiting(game));
    }

    private static EffectDef.CreateCreatureTokens MakeBatch(int count, TokenFateAction action, TokenFateTiming time) =>
        new(QuantityDef.Of(count), 1, 1, ManaColor.Red, Seq.Of(CardSubtype.Elemental), default)
        {
            Fate = new(action, time, count == 1 ? TokenFateReference.It : TokenFateReference.Them),
        };

    private static Permanent PlaceTrigger(TestGame game, StepStateType step, EffectDef effect)
    {
        var source = new Creature("Fixture Trigger", "", 1, 1);
        source.AddAbility(new TriggeredAbilityDef(new TriggerDef.YourStep(step), effect).Build(source, game.Alice));
        game.Place(game.Alice, source);
        return source;
    }
}
