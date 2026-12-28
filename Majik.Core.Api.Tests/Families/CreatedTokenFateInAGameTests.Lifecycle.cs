using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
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
    [InlineData(0)]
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
        if (count == 0)
        {
            Assert.Empty(Waiting(game));
            Assert.Empty(moves);
            return;
        }
        Assert.Equal(count, Assert.Single(Waiting(game)).About.Named.Count);
        await game.BeginStepAsync(StepStateType.End);
        var result = Assert.Single(moves, move => move.Moves.Moves.Any(item => item.ToZone == ZoneType.Graveyard));
        Assert.Equal(count, result.Moves.Moves.Count(item => item.ToZone == ZoneType.Graveyard));
        Assert.Empty(Tokens(game));
        Assert.Empty(Waiting(game));
    }

    [Fact]
    public async Task ACopyGetsItsOwnBatchEvenWhenThoseTokensCannotAttack()
    {
        using var game = TableWithDeck(4);
        var source = (Permanent)game.Place(game.Alice, Geist);
        game.SetTurn(game.Alice);
        var replacement = new TokenFactory.TokenSpec(4, 4, [CardSubtype.Angel], ["Flying", "Vigilance"], [ManaColor.White]);
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == game.Alice, (intent, _) => intent with { Spec = replacement }));
        AttackWith(game, source);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var stack = game.Services.Stack;
            var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
            Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, entry, game.Bob, game.Services.EventBus));
            return PriorityAction.Pass;
        });
        Permanent? first = null;
        Permanent? second = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            first = Assert.Single(Tokens(game), card => card.Controller == game.Alice);
            second = Assert.Single(Tokens(game), card => card.Controller == game.Bob);
            Assert.True(first.HasEffectiveKeyword("Vigilance"));
            Assert.False(second.HasEffectiveKeyword("Vigilance"));
            Assert.NotNull(game.Game.Combat!.AttackOf(first));
            Assert.Null(game.Game.Combat.AttackOf(second));
            Assert.True(second.IsTapped);
            var waiting = Waiting(game).ToArray();
            Assert.Equal(2, waiting.Length);
            Assert.All(waiting, ability => Assert.Same(source, ability.Source));
            Assert.Same(first, Assert.Single(Assert.Single(waiting, ability => ability.Controller == game.Alice).About.StillThere));
            Assert.Same(second, Assert.Single(Assert.Single(waiting, ability => ability.Controller == game.Bob).About.StillThere));
            return PriorityAction.Pass;
        });
        var moves = game.Record<CardMovedEvent>();
        await game.RunTurnAsync(game.Alice);
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Contains(moves, move => move.Card == first && move.ToZone == ZoneType.Exile);
        Assert.Contains(moves, move => move.Card == second && move.ToZone == ZoneType.Exile);
    }

    [Fact]
    public async Task ATokenWithoutALegalDefenderStillEntersAndExpires()
    {
        using var game = TableWithDeck(4);
        var source = new Creature("Fixture Attacker", "", 2, 2);
        var defender = game.Bob;
        var spec = new TokenFactory.TokenSpec(4, 4, [CardSubtype.Angel], ["Flying"], [ManaColor.White]);
        var fate = new TokenFate(TokenFateAction.Exile, TokenFateTiming.EndOfCombat, TokenFateReference.ThatToken);
        source.AddAbility(new TriggeredAbility(source, game.Alice,
            new EventTriggerCondition<CreatureAttacksEvent>((e, _) => e.Attacker == source),
            effects: [new Effect("Create a token attacking the player who was attacked", async ctx =>
            {
                var arrivals = await EntersAttacking.CreateTokenEntrantsAsync(ctx, ctx.Controller, spec, 1, against: defender);
                fate.Schedule(ctx, source, TokenFactory.AboutEntrants(arrivals));
            })]));
        game.Place(game.Alice, source);
        game.SetTurn(game.Alice);
        AttackWith(game, source);
        Task? departure = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            departure = game.Game.ConcedeWhenNextChecked(defender);
            return PriorityAction.Pass;
        });
        (Permanent Token, bool Departed, bool Tapped, bool Attacking)? arrival = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is not { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } entrant }) return;
            arrival = (entrant, defender.HasLost, entrant.IsTapped, game.Game.Combat?.AttackOf(entrant) is not null);
        });
        var moves = game.Record<CardMovedEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.NotNull(arrival);
        Assert.True(arrival.Value.Departed);
        Assert.True(arrival.Value.Tapped);
        Assert.False(arrival.Value.Attacking);
        Assert.Contains(moves, move => move.Card == arrival.Value.Token && move.ToZone == ZoneType.Exile);
    }

    [Fact]
    public async Task EachCombatExpiresItsOwnBatchBeforeTheNextCombatBegins()
    {
        using var game = TableWithDeck(4);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Geist);
        var assault = game.Place(you, "Relentless Assault", ZoneType.Hand);
        var script = game.Script(you);
        game.SetTurn(you);
        script.QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            game.AddMana(you, "2RR");
            return new PriorityAction.CastSpell(assault, []);
        });
        AttackWith(game, source);
        script.QueueAttackers(new CombatPlan([new(source, game.Carol)]));
        var arrived = new List<Permanent>();
        var expired = new List<Permanent>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card is not Permanent { IsToken: true } entrant) return;
            if (move.ToZone == ZoneType.Battlefield)
            {
                Assert.Equal(arrived, expired);
                arrived.Add(entrant);
            }
            if (move.ToZone != ZoneType.Exile) return;
            Assert.Equal(StepStateType.EndOfCombat, game.Game.CurrentStep);
            expired.Add(entrant);
        });

        await game.RunTurnAsync(you);

        Assert.Equal(2, expired.Count);
        Assert.Equal(arrived, expired);
        Assert.Empty(Waiting(game));
    }

    [Theory]
    [InlineData(TokenFateTiming.NextEndStep)]
    [InlineData(TokenFateTiming.YourNextEndStep)]
    public async Task TokensCreatedDuringAnEndStepStayUntilAnEligibleLaterEndStep(TokenFateTiming timing)
    {
        using var game = TableWithDeck(4);
        var you = game.Alice;
        var source = PlaceTrigger(game, StepStateType.End, MakeBatch(1, TokenFateAction.Exile, timing));
        game.SetTurn(you, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.End);
        var token = Assert.Single(Tokens(game));
        game.Leave(source, ZoneType.Graveyard);

        game.SetTurn(game.Bob, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(timing == TokenFateTiming.YourNextEndStep, token.IsPresentOnBattlefield);

        game.SetTurn(you, StepStateType.PostCombatMain, turn: 2);
        await game.BeginStepAsync(StepStateType.End);
        Assert.False(token.IsPresentOnBattlefield);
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
