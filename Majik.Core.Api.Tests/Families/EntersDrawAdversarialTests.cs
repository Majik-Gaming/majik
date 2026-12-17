using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class EntersDrawAdversarialTests
{
    private const string Strix = "Baleful Strix";

    private static TestGame ThreeSeats(int cards = 8) =>
        new(new(Deck: Library(cards)), new(Deck: Library(cards)), new(Deck: Library(cards)));

    private static string[] Library(int cards) =>
        Enumerable.Range(0, cards).Select(i => KeywordLines.Library[i % KeywordLines.Library.Length]).ToArray();

    [Theory]
    [InlineData("Arcum's Astrolabe")]
    [InlineData(Strix)]
    [InlineData("Council of Advisors")]
    [InlineData("Jungle Barrier")]
    [InlineData("Kindly Customer")]
    [InlineData("Roving Harper")]
    [InlineData("Striped Bears")]
    public void TheNamedCard_PassesBothDeckGates(string name)
    {
        NamedCardFactory.GeneratedDefinitionNames.Should().Contain(name);
        CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, 2).Should().BeEmpty();
        CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, 3).Should().BeEmpty();
    }

    [Fact]
    public async Task TheEnteringControllerDraws_AfterTheSourceChangesHandsAndLeaves()
    {
        using var game = ThreeSeats();
        var card = (Permanent)ControlledNotOwned.Put(game, game.Bob, game.Carol, Strix);
        var top = game.Carol.Zones.Library.GetCards().First();
        var drawn = game.Record<CardDrawnEvent>();
        var bounce = game.Place(game.Alice, "Boomerang", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        AtPriority(game, card, () =>
        {
            ((ITriggeredAbility)game.Services.Stack.Top!).Controller.Should().BeSameAs(game.Carol);
            game.Services.Effects.Register(ControlEffects.Gain(card, game.Alice));
            card.Controller.Should().BeSameAs(game.Alice);
            game.Script(game.Alice).QueueTargets([card]);
            return new PriorityAction.CastSpell(bounce, []);
        });

        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Hand);
        game.Bob.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(card);
        drawn.Should().ContainSingle().Which.Should().Match<CardDrawnEvent>(d => d.Player == game.Carol && d.Card == top);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Concession_RemovesTheDrawOnlyWhenItsControllerLeaves(bool controllerLeaves)
    {
        using var game = ThreeSeats();
        var card = ControlledNotOwned.Put(game, game.Bob, game.Carol, Strix);
        var leaving = controllerLeaves ? game.Carol : game.Bob;
        var survivorDraws = game.Record<CardDrawnEvent>();
        Task? concession = null;
        AtPriority(game, card, () =>
        {
            concession = game.Game.ConcedeWhenNextChecked(leaving);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);

        game.Game.Departures.Should().ContainSingle().Which.Player.Should().BeSameAs(leaving);
        game.Services.Stack.Count.Should().Be(0);
        if (controllerLeaves)
        {
            survivorDraws.Should().BeEmpty();
            card.Controller.Should().BeSameAs(game.Bob);
        }
        else survivorDraws.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Carol);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(50)]
    [InlineData(100)]
    public async Task ASharedEntryEvent_ProducesOneDrawPerCopiedPermanent(int count)
    {
        using var game = ThreeSeats(cards: count);
        var original = (Permanent)game.Place(game.Bob, Strix);
        var top = game.Carol.Zones.Library.GetCards().ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        var moved = game.Record<CardMovedEvent>();
        var copies = TokenFactory.CreateCopies(original, game.Carol, count, game.Services.Zones);
        var batch = moved.Where(e => e.ToZone == ZoneType.Battlefield).Select(e => e.Simultaneous).ToArray();
        batch.Should().HaveCount(count).And.OnlyContain(e => e != null && e == batch[0]);
        game.Services.Triggers.QueuedSince(0).Select(t => t.Source).Should().Equal(copies);
        drawn.Should().BeEmpty();

        await game.ResolveAsync();

        drawn.Select(d => d.Card).Should().Equal(top);
        drawn.Should().OnlyContain(d => d.Player == game.Carol);
        game.Carol.HasLost.Should().BeFalse("drawing the last card does not lose the game");
    }

    [Fact]
    public async Task Blink_ReturnsANewObject_AndTriggersAgain()
    {
        using var game = ThreeSeats();
        var drawn = game.Record<CardDrawnEvent>();
        var card = await game.EnterAsync(game.Alice, Strix);
        var first = card.Ref;
        var top = game.Alice.Zones.Library.GetCards().Take(2).ToArray();
        await game.ResolveAsync();

        await ScenarioKit.Cast(game, game.Alice, "Cloudshift", "W", card);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        card.Ref.Should().NotBe(first);
        drawn.Select(d => d.Card).Should().Equal(top);
    }

    [Fact]
    public async Task ADrawingLimit_StopsTheDrawButNotTheTrigger()
    {
        using var game = ThreeSeats();
        game.Place(game.Bob, "Spirit of the Labyrinth");
        await ScenarioKit.Cast(game, game.Alice, "Reach Through Mists", "U");
        await game.ResolveAsync();
        var top = game.Alice.Zones.Library.GetCards().First();
        var drawn = game.Record<CardDrawnEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();
        var card = await game.EnterAsync(game.Alice, Strix);
        await game.ResolveAsync();

        resolved.Should().ContainSingle(e => e.StackObject is ITriggeredAbility && ((ITriggeredAbility)e.StackObject).Source == card);
        drawn.Should().BeEmpty();
        game.Alice.Zones.Library.GetCards().First().Should().BeSameAs(top);
    }

    [Fact]
    public async Task ACreatureEnteringWithoutAbilities_DoesNotTrigger()
    {
        using var game = ThreeSeats();
        game.Place(game.Bob, "Dress Down");
        var drawn = game.Record<CardDrawnEvent>();
        var card = await game.EnterAsync(game.Alice, Strix);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        drawn.Should().BeEmpty("Dress Down removes the ability as Strix enters (CR 603.6b)");
    }

    [Fact]
    public async Task AControllerConcedingDuringDredge_LeavesNoPendingDraw()
    {
        using var game = ThreeSeats();
        game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var drawn = game.Record<CardDrawnEvent>();
        await game.EnterAsync(game.Alice, Strix);
        var agent = new DredgeChoice();
        game.SetAgent(game.Alice, agent);
        var resolving = game.ResolveAsync();
        (await Task.WhenAny(resolving, agent.Asked.Task).WaitAsync(HangGuard.Bound)).Should().BeSameAs(agent.Asked.Task);
        var concession = game.Game.ConcedeWhenNextChecked(game.Alice);
        agent.Answer.SetResult(false);
        await resolving.WaitAsync(HangGuard.Bound);
        await concession.WaitAsync(HangGuard.Bound);

        drawn.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        game.Players.Select(p => p.HasLost).Should().Equal(true, false, false);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        game.Services.Triggers.PendingCount.Should().Be(0);
    }

    [Fact]
    public async Task DrawingWithAnEmptyLibrary_LosesOnlyTheController()
    {
        using var game = ThreeSeats(cards: 0);
        await game.EnterAsync(game.Alice, Strix);
        game.Alice.HasLost.Should().BeFalse();
        await game.ResolveAsync();

        game.Players.Select(p => p.HasLost).Should().Equal(true, false, false);
    }

    [Fact]
    public async Task Forks_WithTheTriggerPending_CanDrawOrDredgeIndependently()
    {
        using var game = ThreeSeats();
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var top = game.Alice.Zones.Library.GetCards().First();
        var card = await game.EnterAsync(game.Alice, Strix);
        game.Script(game.Alice).QueueYesNo(false);
        SandboxGame? parent = null;
        AtPriority(game, card, () =>
        {
            parent = Fork(game.Players, game.Services.Stack, dredge: false);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        var originalFork = Assert.IsType<SandboxGame>(parent);
        var child = Fork(originalFork.State.Players, originalFork.Game.Services.Stack, dredge: true);
        child.State.IsComplete.Should().BeTrue();
        using (child.Driver.Open()) await child.Driver.PriorityRoundAsync();
        var alice = originalFork.State.PlayerFor(game.Alice);
        child.State.PlayerFor(alice).Zones.Hand.GetCards().Should().ContainSingle().Which.InstanceId.Should().Be(imp.InstanceId);
        alice.Zones.Hand.GetCards().Should().BeEmpty();
        originalFork.Game.Services.Stack.Count.Should().Be(1);

        using (originalFork.Driver.Open()) await originalFork.Driver.PriorityRoundAsync();
        alice.Zones.Hand.GetCards().Should().ContainSingle().Which.InstanceId.Should().Be(top.InstanceId);
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(top);

        SandboxGame Fork(IReadOnlyList<Majik.Core.Players.Player> players, Majik.Core.Stack.Stack stack, bool dredge) =>
            SandboxGame.From(players, new GameRandom(1), player =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                if (player.Id == game.Alice.Id) script.QueueYesNo(dredge);
                return script;
            }, stack, cardRepo: EmbeddedCardRepository.Shared);
    }

    private static void AtPriority(TestGame game, Card card, Func<PriorityAction> action) =>
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeAssignableTo<ITriggeredAbility>().Which.Source.Should().BeSameAs(card);
            return action();
        });

    private sealed class DredgeChoice : StubAgent, IPlayerAgent
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }
}
