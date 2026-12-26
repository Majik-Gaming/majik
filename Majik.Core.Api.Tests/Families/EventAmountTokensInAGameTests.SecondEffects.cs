using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EventAmountTokensInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PreventionSetsTheCountBeforeOneDoubledBatchAndEntryTriggersUseApnap(int seats)
    {
        using var game = NewGame(seats);
        var elsha = (Permanent)game.Place(game.Alice, Elsha);
        MakeThreePower(game, elsha);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
        var active = game.Place(game.Alice, "Impact Tremors");
        var defender = game.Players[^1];
        var nonactive = game.Place(defender, "Soul Warden");
        var batches = game.Record<CardsMovedTogetherEvent>();
        var resolves = game.Record<StackObjectResolvedEvent>();

        await Attack(game, elsha, defender);

        var batch = Assert.Single(batches.Where(batch => batch.Moves.Moves.Any(move => move.Card.Name == "Monk Token")));
        Assert.Equal(4, batch.Moves.Moves.Count);
        Assert.All(batch.Moves.Moves, move => Assert.Equal(("Monk Token", ZoneType.Battlefield), (move.Card.Name, move.ToZone)));
        Assert.Equal(4, Tokens(game.Alice).Length);
        var sources = resolves.Select(e => e.StackObject).OfType<TriggeredAbility>()
            .Select(firing => firing.Source).Where(source => source == active || source == nonactive);
        Assert.Equal(Enumerable.Repeat(nonactive, 4).Concat(Enumerable.Repeat(active, 4)), sources);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachMonkHasOneProwessTriggerForACastAndNoneForACopy(int seats)
    {
        using var game = NewGame(seats);
        var elsha = (Permanent)game.Place(game.Alice, Elsha);
        MakeThreePower(game, elsha);
        await Attack(game, elsha, game.Players[^1]);
        var monks = Tokens(game.Alice);
        Assert.Equal(3, monks.Length);
        var prowess = game.Record<TriggeredAbilityTriggeredEvent>();
        var opt = game.Place(game.Alice, "Opt", ZoneType.Hand);
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, opt));
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Alice);

        await game.ResolveAsync();

        foreach (var permanent in monks.Append(elsha))
        {
            Assert.Single(prowess, e => ReferenceEquals(e.Ability.Source, permanent));
            Assert.Equal(2, permanent.GetEffectivePower());
            Assert.Equal(2, permanent.GetEffectiveToughness());
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ElshasTrampleUsesOnlyTheDoubledDamagePastTheBlockerEvenIfElshaDies(int seats)
    {
        using var game = NewGame(seats);
        var defender = game.Players[^1];
        game.Place(defender, "Furnace of Rath");
        var elsha = (Permanent)game.Place(game.Alice, Elsha);
        MakeThreePower(game, elsha);
        var blocker = (Permanent)game.Place(defender, "Grizzly Bears");
        game.Script(defender).QueueBlockers(new BlockPlan([new(blocker, elsha)]));

        await Attack(game, elsha, defender);

        Assert.Equal((ZoneType.Graveyard, ZoneType.Graveyard), (elsha.Zone, blocker.Zone));
        Assert.Equal(18, defender.LifeTotal);
        Assert.Equal(2, Tokens(game.Alice).Length);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AStolenOrClonedElshaCanLeaveAfterTheHitWithoutMovingItsTokens(int seats, bool cloneIt)
    {
        using var game = NewGame(seats);
        var original = (Permanent)game.Place(game.Bob, Elsha);
        Permanent attacker;
        if (cloneIt)
        {
            game.Script(game.Alice).QueueFromPile(original);
            attacker = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        }
        else
        {
            attacker = original;
            game.Services.Effects.Register(ControlEffects.Gain(attacker, game.Alice));
        }
        MakeThreePower(game, attacker);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(game.Alice, firing.Controller);
            Assert.Same(attacker, firing.Source);
            game.Leave(attacker, ZoneType.Exile);
            return PriorityAction.Pass;
        });

        await Attack(game, attacker, game.Players[^1]);

        Assert.Equal(3, Tokens(game.Alice).Length);
        Assert.Empty(game.Players.Skip(1).SelectMany(Tokens));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task FirstAndRegularDamageStepsCreateTheirOwnAmount(int seats, bool doubleStrike)
    {
        using var game = NewGame(seats);
        var elsha = (Permanent)game.Place(game.Alice, Elsha);
        MakeThreePower(game, elsha);
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(elsha, doubleStrike ? "Double strike" : "First strike"));
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
        var hits = game.Record<CombatDamageDealtEvent>();
        var batches = game.Record<CardsMovedTogetherEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(elsha, 2, 0));
            return PriorityAction.Pass;
        });

        await Attack(game, elsha, game.Players[^1]);

        Assert.Equal(doubleStrike ? [(2, true), (5, false)] : new[] { (2, true) },
            hits.Select(hit => (hit.Amount, hit.IsFirstStrike)));
        Assert.Equal(doubleStrike ? [2, 5] : new[] { 2 }, batches.Select(batch =>
            batch.Moves.Moves.Count(move => move.Card.Name == "Monk Token")).Where(count => count > 0));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FullyPreventedDamageStartsNoFiringOrBatch(int seats)
    {
        using var game = NewGame(seats);
        var elsha = (Permanent)game.Place(game.Alice, Elsha);
        MakeThreePower(game, elsha);
        game.Services.Replacements.Register(new PreventAllCombatDamageShield());
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var triggers = game.Record<TriggeredAbilityTriggeredEvent>();

        await Attack(game, elsha, game.Players[^1]);

        Assert.Equal(20, game.Players[^1].LifeTotal);
        Assert.DoesNotContain(triggers, e => e.Ability.Source == elsha);
        Assert.Empty(Tokens(game.Alice));
    }

    [Theory]
    [InlineData(Elsha, "Monk Token", true)]
    [InlineData("Beetleback Chief", "Goblin Token", true)]
    [InlineData("Old Gnawbone", "Treasure Token", true)]
    [InlineData(Elsha, "Monk Token", false)]
    public async Task ADepartureDuringTokenReplacementOrderingRejudgesTheWholeBatch(string name, string token, bool creatorLeaves)
    {
        using var game = NewGame(4);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var departing = creatorLeaves ? game.Alice : game.Bob;
        game.Services.Replacements.Register<TokenCreationIntent>(new AddAToken(creatorLeaves ? null : departing));
        var choice = new DeferredReplacementChoice();
        var batches = game.Record<CardsMovedTogetherEvent>();
        Task resolving;
        if (name == "Beetleback Chief")
        {
            await game.EnterAsync(game.Alice, name);
            game.SetAgent(game.Alice, choice);
            resolving = game.ResolveAsync();
        }
        else
        {
            var attacker = (Permanent)game.Place(game.Alice, name);
            if (name == Elsha) MakeThreePower(game, attacker);
            game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
            {
                game.SetAgent(game.Alice, choice);
                return PriorityAction.Pass;
            });
            resolving = Attack(game, attacker, game.Players[^1]);
        }
        try
        {
            Assert.Same(choice.Asked.Task, await Task.WhenAny(resolving, choice.Asked.Task).WaitAsync(HangGuard.Bound));
            Assert.Empty(Tokens(game.Alice));
            _ = game.Game.ConcedeWhenNextChecked(departing);
        }
        finally
        {
            choice.Answer.TrySetResult(0);
        }
        await resolving.WaitAsync(HangGuard.Bound);

        Assert.True(departing.HasLost);
        if (creatorLeaves)
        {
            Assert.Empty(game.Players.SelectMany(Tokens));
            Assert.DoesNotContain(batches, batch => batch.Moves.Moves.Any(move => move.Card.Name == token));
        }
        else
        {
            Assert.Equal(6, Tokens(game.Alice).Length);
            Assert.Equal(6, Assert.Single(batches.Where(batch => batch.Moves.Moves.Any(move => move.Card.Name == token))).Moves.Moves.Count);
        }
    }

    // CR 616.1: doubling then adding one and adding one then doubling are different outcomes.
    private sealed class AddAToken(Player? owner) : IReplacementEffect<TokenCreationIntent>
    {
        public bool OneShot => false;
        public object? Tag => "AddAToken";

        public bool Applies(TokenCreationIntent intent, IReadOnlyList<object> history) => owner?.HasLost != true;

        public TokenCreationIntent Replace(TokenCreationIntent intent, IReadOnlyList<object> history) =>
            intent with { Count = intent.Count + 1 };
    }

    private sealed class DeferredReplacementChoice : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseReplacementOrderAsync(GameContext ctx, IReadOnlyList<string> options, CancellationToken ct)
        {
            Assert.Equal(2, options.Count);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }
}
