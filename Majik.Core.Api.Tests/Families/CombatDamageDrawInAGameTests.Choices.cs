using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatDamageDrawInAGameTests
{
    [Fact]
    public async Task ReplacingTheSecondDrawWaitsBeforeContinuingTheCount()
    {
        using var game = NewGame(4);
        var source = (Permanent)game.Place(game.Alice, Fear);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, 1, 0));
        var drawn = game.Record<CardDrawnEvent>();
        var choice = new DeferredDredge();
        Card? imp = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.Services.EventBus.Subscribe<CardDrawnEvent>(draw =>
            {
                if (draw.Player == game.Alice && imp is null)
                    imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
            });
            game.SetAgent(game.Alice, choice);
            return PriorityAction.Pass;
        });

        var attacking = Attack(game, source, game.Players[3]);
        try
        {
            Assert.Same(choice.Asked.Task, await Task.WhenAny(attacking, choice.Asked.Task).WaitAsync(HangGuard.Bound));
            Assert.Equal(2, drawn.Count); // One for the turn and one from the instruction.
            Assert.Equal(ZoneType.Graveyard, imp!.Zone);
        }
        finally
        {
            choice.Answer.TrySetResult(true);
        }

        await attacking.WaitAsync(HangGuard.Bound);
        Assert.Equal(3, drawn.Count); // The second draw was replaced, and the third still happens.
        Assert.Equal(ZoneType.Hand, imp!.Zone);
        Assert.Equal(1, choice.Offers);
        Assert.Equal(17, game.Players[3].LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SelkieWalksPastTheIslandAndMakesOneChoiceForTheWholeDraw(int seats, bool accept)
    {
        using var game = NewGame(seats);
        var source = (Permanent)game.Place(game.Alice, "Cold-Eyed Selkie");
        var defender = game.Players[^1];
        game.Place(defender, "Island");
        var blocker = (Permanent)game.Place(defender, "Grizzly Bears");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, 2, 0));
        game.Script(game.Alice).QueueYesNo(accept);
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);

        await Attack(game, source, defender);

        var answer = Assert.Single(decisions.Entries, entry => entry.Decision is YesNo
            && entry.Decision.Context.SourceName == source.Name);
        Assert.Equal(accept, Assert.IsType<bool>(answer.Answer));
        var block = Assert.Single(decisions.Entries.Select(entry => entry.Decision).OfType<DeclareBlockers>(),
            decision => decision.For == defender);
        Assert.NotNull(block.Request.Check(new BlockPlan([new(blocker, source)])));
        Assert.Equal(17, defender.LifeTotal);
        Assert.Equal(accept ? 4 : 1, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HulkDrawsOnlyForDamageTrampledPastTheBlocker(int seats)
    {
        using var game = NewGame(seats);
        var source = (Permanent)game.Place(game.Alice, "Professor Hulk");
        var defender = game.Players[^1];
        var blocker = (Permanent)game.Place(defender, "Grizzly Bears");
        game.Script(defender).QueueBlockers(new BlockPlan([new(blocker, source)]));

        await Attack(game, source, defender);

        Assert.Equal(ZoneType.Graveyard, blocker.Zone);
        Assert.Equal(16, defender.LifeTotal);
        Assert.Equal(5, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AprilFinishesDrawingBeforeChoosingTheDiscard(int seats)
    {
        using var game = NewGame(seats);
        var source = (Permanent)game.Place(game.Alice, "April, Reporter of the Weird");
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueFromHand(candidates =>
        {
            Assert.Equal(3, drawn.Count);
            return drawn[^1].Card;
        });

        await Attack(game, source, game.Players[^1]);

        Assert.Same(drawn[^1].Card, Assert.Single(discarded).Card);
        Assert.Equal(2, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GlintEyePaysItsDiscardCostAndThePumpChangesTheHit(int seats)
    {
        using var game = NewGame(seats);
        var source = (Permanent)game.Place(game.Alice, "Glint-Eye Nephilim");
        var card = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var discarded = game.Record<DiscardedEvent>();
        var defender = game.Players[^1];
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueFromHand(card);
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.Equal(3, source.GetEffectivePower());
        Assert.True(Assert.Single(discarded).WasCost);
        Assert.Equal(ZoneType.Graveyard, card.Zone);

        await Attack(game, source, defender);

        Assert.Equal(17, defender.LifeTotal);
        Assert.Equal(4, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(5, true)]
    public async Task BotUsesThePublicHitAmountAndItsRemainingLibrary(int librarySize, bool accepts)
    {
        using var game = new TestGame(alice: new(Deck: Enumerable.Repeat("Forest", librarySize).ToArray()));
        var source = (Permanent)game.Place(game.Alice, "Cold-Eyed Selkie");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(source, 2, 0));
        var drawn = game.Record<CardDrawnEvent>();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default")));
            return PriorityAction.Pass;
        });

        await Attack(game, source, game.Bob);

        var answer = Assert.Single(decisions.Entries, entry => entry.Decision is YesNo
            && entry.Decision.Context.SourceName == source.Name);
        Assert.Equal(accepts, Assert.IsType<bool>(answer.Answer));
        Assert.Equal(accepts ? 4 : 1, drawn.Count);
        Assert.False(game.Alice.HasLost);
    }

    private sealed class DeferredDredge : StubAgent, IPlayerAgent
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Offers { get; private set; }

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            Assert.Equal("Stinkweed Imp", sourceCardName);
            Offers++;
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }
}
