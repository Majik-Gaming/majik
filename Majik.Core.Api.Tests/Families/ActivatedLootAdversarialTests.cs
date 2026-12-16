using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.ActivatedLootProofTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class ActivatedLootAdversarialTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task TheLootingSeatOrdersCompetingDredgesBeforeChoosingADiscard(int order)
    {
        using var game = new TestGame(bob: new TestSeat(Deck: ScenarioKit.Library[..8]), carol: new());
        var source = ScenarioKit.Steal(game, game.Alice, game.Bob, TwoDraws);
        var imps = Enumerable.Range(0, 2).Select(_ => game.Place(game.Bob, "Stinkweed Imp", ZoneType.Graveyard)).ToArray();
        var old = game.Place(game.Bob, "Shock", ZoneType.Hand);
        var library = game.Bob.Zones.Library.GetCards().ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        var bob = game.Script(game.Bob);
        bob.QueueReplacementOrder(order);
        bob.QueueYesNo(true);
        bob.QueueFromHand(options =>
        {
            options.Should().BeEquivalentTo([old, imps[order], library[5]]);
            drawn.Should().ContainSingle().Which.Card.Should().BeSameAs(library[5]);
            return imps[order];
        });

        Pay(game, game.Bob, "{5}");
        (await game.ActivateAsync(game.Bob, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        bob.ReplacementOrdersAsked.Should().ContainSingle();
        game.Script(game.Alice).ReplacementOrdersAsked.Should().BeEmpty();
        game.Script(game.Carol).ReplacementOrdersAsked.Should().BeEmpty();
        game.Bob.Zones.Hand.GetCards().Should().BeEquivalentTo([old, library[5]]);
        game.Bob.Zones.Library.GetCards().Should().Equal(library.Skip(6));
        discarded.Select(e => (e.Player, e.Card, e.WasCost)).Should().Equal((game.Bob, imps[order], false));
    }

    [Fact]
    public async Task SimultaneousRemovalLeavesThePaidActivationWithItsController()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat);
        var source = ScenarioKit.Steal(game, game.Alice, game.Bob, OneDraw);
        var other = game.Place(game.Carol, "Grizzly Bears");
        var stone = game.Place(game.Carol, "Oblivion Stone");
        await game.RunTurnAsync(game.Bob, 2);
        var old = game.Place(game.Bob, "Shock", ZoneType.Hand);
        var expectedDraw = game.Bob.Zones.Library.GetCards().First();
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Bob).QueueFromHand(old);

        Pay(game, game.Bob, "{1}{U}");
        (await game.ActivateAsync(game.Bob, Ability(source))).Should().BeTrue();
        Pay(game, game.Carol, "{5}");
        (await game.ActivateAsync(game.Carol, stone.Abilities.OfType<IActivatedAbility>().Last())).Should().BeTrue();
        await game.ResolveAsync();

        var sourceMove = moves.Should().ContainSingle(e => e.Card == source && e.ToZone == ZoneType.Graveyard).Which;
        sourceMove.Simultaneous.Should().NotBeNull().And.BeSameAs(
            moves.Should().ContainSingle(e => e.Card == other && e.ToZone == ZoneType.Graveyard).Which.Simultaneous);
        var draw = drawn.Should().ContainSingle().Which;
        draw.Timestamp.Should().BeAfter(sourceMove.Timestamp);
        (draw.Player, draw.Card).Should().Be((game.Bob, expectedDraw));
        discarded.Select(e => (e.Player, e.Card)).Should().Equal((game.Bob, old));
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrawAndDiscardTriggersWaitForLootToFinish(bool exileInstead)
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, OneDraw);
        var sheoldred = game.Place(game.Alice, "Sheoldred, the Apocalypse");
        var mako = game.Place(game.Alice, "Marauding Mako");
        var old = game.Place(game.Alice, "Shock", ZoneType.Hand);
        if (exileInstead) game.Place(game.Bob, "Leyline of the Void");
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        var priorities = game.Record<PriorityReceivedEvent>();
        var discarded = game.Record<DiscardedEvent>();
        var priorityCountAtDiscard = -1;
        game.Script(game.Alice).QueueFromHand(_ =>
        {
            game.Services.Triggers.PendingCount.Should().Be(1);
            firings.Select(e => e.Ability.Source).Should().Equal(sheoldred);
            game.Services.Stack.GetAll().Should().NotContain(e => e is ITriggeredAbility);
            priorityCountAtDiscard = priorities.Count;
            return old;
        });
        game.Services.EventBus.Subscribe<DiscardedEvent>(_ =>
        {
            priorities.Should().HaveCount(priorityCountAtDiscard);
            game.Services.Stack.CurrentlyResolving.Should().BeOfType<StackActivation>();
            game.Services.Stack.GetAll().Should().NotContain(e => e is ITriggeredAbility);
        });
        Pay(game, game.Alice, "{1}{U}");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        firings.Select(e => e.Ability.Source).Should().Equal(sheoldred, mako);
        firings[0].TriggeringEvent.Should().BeOfType<CardDrawnEvent>();
        var discard = discarded.Should().ContainSingle().Which;
        firings[1].TriggeringEvent.Should().BeSameAs(discard);
        discard.Together.Discards.Should().Equal(discard);
        old.Zone.Should().Be(exileInstead ? ZoneType.Exile : ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(22);
        game.Services.Stack.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task TheCopyPaysNothingAndLootsForItsControllerAfterTheSourceLeaves()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat);
        var source = ScenarioKit.Steal(game, game.Alice, game.Bob, TwoDraws);
        var oldBob = game.Place(game.Bob, "Memnite", ZoneType.Hand);
        var oldCarol = game.Place(game.Carol, "Shock", ZoneType.Hand);
        game.Script(game.Bob).QueueFromHand(oldBob);
        game.Script(game.Carol).QueueFromHand(oldCarol);
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        Pay(game, game.Bob, "{5}");
        (await game.ActivateAsync(game.Bob, Ability(source))).Should().BeTrue();
        OntoTheStack.CopyActivation(game.Services.Stack, Assert.IsType<StackActivation>(game.Services.Stack.Top), game.Carol,
            game.Services.EventBus);
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        drawn.Select(e => e.Player).Should().Equal(game.Carol, game.Carol, game.Bob, game.Bob);
        discarded.Select(e => e.Card).Should().Equal(oldCarol, oldBob);
        discarded[0].Together.Should().NotBeSameAs(discarded[1].Together);
        game.Alice.Zones.Library.Count.Should().Be(ScenarioKit.Library.Length);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task MissingDrawsStillLeadToDiscardBeforeAnyEmptyLibraryLoss(bool oldInHand, bool prevent)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, OneDraw);
        var old = oldInHand ? game.Place(game.Alice, "Memnite", ZoneType.Hand) : null;
        if (prevent)
            game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
                (intent, _) => intent.Player == game.Alice, (_, _) => null, oneShot: true));
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        bool? lostWhenDiscarding = null;
        game.Services.EventBus.Subscribe<DiscardedEvent>(_ => lostWhenDiscarding = game.Alice.HasLost);
        Pay(game, game.Alice, "{1}{U}");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        drawn.Should().BeEmpty();
        game.Alice.HasLost.Should().Be(!prevent);
        if (old is null) discarded.Should().BeEmpty();
        else
        {
            discarded.Should().ContainSingle().Which.Card.Should().BeSameAs(old);
            lostWhenDiscarding.Should().BeFalse();
        }
    }

    [Fact]
    public async Task TheSecondDrawCanFailAfterTheFirstThenTheOnlyCardIsDiscarded()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]));
        var source = (Permanent)game.Place(game.Alice, TwoDraws);
        var only = game.Alice.Zones.Library.GetCards().Single();
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        var log = new DecisionLog();
        log.Attach(game.Game);
        Pay(game, game.Alice, "{5}");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        drawn.Should().ContainSingle().Which.Card.Should().BeSameAs(only);
        discarded.Should().ContainSingle().Which.Card.Should().BeSameAs(only);
        log.Entries.Should().NotContain(e => e.Decision.Context.Reason == DecisionReason.FromHand);
        game.Alice.HasLost.Should().BeTrue();
    }

    [Theory]
    [InlineData("{1}")]
    [InlineData("{2}")]
    public async Task InsufficientOrWrongManaLeavesTheSourceUntapped(string mana)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, OneDraw);
        Pay(game, game.Alice, mana);
        var before = game.Alice.ManaPool.Counts;
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeFalse();
        game.Alice.ManaPool.Counts.Should().Be(before);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        source.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(OneDraw, "{1}{U}", false)]
    [InlineData("Jalum Tome", "{2}", true)]
    [InlineData("Bonded Fetch", "", true)]
    public async Task TheTapCostChecksSummoningSicknessForCreaturesWithoutHaste(string name, string mana, bool offered)
    {
        using var game = new TestGame();
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        Pay(game, game.Alice, mana);
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().Be(offered);
        source.IsTapped.Should().Be(offered);
        game.Services.Stack.IsEmpty.Should().Be(!offered);
    }

    [Fact]
    public async Task TwoOldCardsStillGiveAMandatoryChoiceWhenTheDrawIsPrevented()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, OneDraw);
        var keep = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var discard = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == game.Alice, (_, _) => null, oneShot: true));
        game.Script(game.Alice).QueueFromHand(options =>
        {
            options.Should().BeEquivalentTo([keep, discard]);
            return discard;
        });
        Pay(game, game.Alice, "{1}{U}");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeFalse();
        game.Alice.Zones.Hand.GetCards().Should().Equal(keep);
        game.Alice.Zones.Graveyard.GetCards().Should().Equal(discard);
    }

    [Theory]
    [InlineData("Forest", false)]
    [InlineData("Snow-Covered Forest", true)]
    public async Task SnowMustComeFromASnowSource(string land, bool accepted)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island"]));
        var source = (Permanent)game.Place(game.Alice, "Pilfering Hawk");
        var payment = (Permanent)game.Place(game.Alice, land);
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().Be(accepted);
        source.IsTapped.Should().Be(accepted);
        payment.IsTapped.Should().Be(accepted);
        game.Services.Stack.IsEmpty.Should().Be(!accepted);
        if (accepted)
        {
            var discarded = game.Record<DiscardedEvent>();
            await game.ResolveAsync();
            discarded.Should().ContainSingle().Which.Card.Name.Should().Be("Island");
        }
    }

    // CR 701.6a-b: a countered ability does nothing, and what was paid for it stays paid.
    [Fact]
    public async Task ACounteredActivationRefundsNothingAndNeitherDrawsNorDiscards()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, OneDraw);
        var old = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        Pay(game, game.Alice, "{1}{U}");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await ScenarioKit.Cast(game, game.Bob, "Tale's End", "{1}{U}", game.Services.Stack.GetAll().Single());
        await game.ResolveAsync();

        game.Services.Stack.IsEmpty.Should().BeTrue();
        drawn.Should().BeEmpty();
        discarded.Should().BeEmpty();
        source.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        game.Alice.Zones.Hand.GetCards().Should().Equal(old);
    }

    // CR 121.2b: a limit stops the draw past it, never the discard that follows.
    [Fact]
    public async Task ADrawLimitStopsTheSecondDrawAndNotTheDiscard()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        game.Place(game.Bob, "Narset, Parter of Veils");
        var source = (Permanent)game.Place(game.Alice, TwoDraws);
        var old = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var top = game.Alice.Zones.Library.GetCards().First();
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueFromHand(old);
        Pay(game, game.Alice, "{5}");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        drawn.Should().ContainSingle().Which.Card.Should().BeSameAs(top);
        discarded.Should().ContainSingle().Which.Card.Should().BeSameAs(old);
        game.Alice.Zones.Hand.GetCards().Should().Equal(top);
    }

    // CR 121.4, 121.6a, 704.5b: each attempt is replaced on its own. Only replacing both avoids the loss.
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(0, false)]
    public async Task ReplacingOneOfTwoEmptyLibraryDrawsDoesNotEraseTheOther(int onlyAttempt, bool loses)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, TwoDraws);
        var old = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var attempt = 0;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == game.Alice,
            (intent, _) => ++attempt == onlyAttempt || onlyAttempt == 0 ? null : intent));
        var discarded = game.Record<DiscardedEvent>();
        Pay(game, game.Alice, "{5}");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        attempt.Should().Be(2);
        discarded.Should().ContainSingle().Which.Card.Should().BeSameAs(old);
        game.Alice.HasLost.Should().Be(loses);
    }

    // CR 109.5, 113.7a, 400.7: the source returns to its owner as a new object, and the activation is still its activator's.
    [Fact]
    public async Task ASourceThatReturnsToItsOwnerIsANewObjectTheActivationDoesNotTouch()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat);
        var source = ScenarioKit.Steal(game, game.Alice, game.Bob, OneDraw);
        source.ClearSummoningSickness();
        var old = game.Place(game.Bob, "Memnite", ZoneType.Hand);
        var top = game.Bob.Zones.Library.GetCards().First();
        game.Script(game.Bob).QueueFromHand(old);
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        Pay(game, game.Bob, "{1}{U}");
        (await game.ActivateAsync(game.Bob, Ability(source))).Should().BeTrue();
        game.Leave(source, ZoneType.Exile);
        var returned = (Permanent)await game.EnterAsync(game.Alice, source);
        await game.ResolveAsync();

        drawn.Should().ContainSingle(e => e.Player == game.Bob && e.Card == top);
        discarded.Should().ContainSingle(e => e.Player == game.Bob && e.Card == old);
        returned.Controller.Should().BeSameAs(game.Alice);
        returned.IsTapped.Should().BeFalse();
        Ability(returned).Controller.Should().BeSameAs(game.Alice);
        game.Alice.Zones.Hand.Count.Should().Be(0);
        game.Alice.Zones.Library.Count.Should().Be(ScenarioKit.Library.Length);
    }

    // CR 800.4a: the activation leaves with the player who controls it, not with the source's owner or a bystander.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task AnActivationLeavesTheStackOnlyWithItsController(int leaver, bool resolves)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat);
        var source = ScenarioKit.Steal(game, game.Alice, game.Bob, OneDraw);
        source.ClearSummoningSickness();
        var old = game.Place(game.Bob, "Memnite", ZoneType.Hand);
        if (resolves) game.Script(game.Bob).QueueFromHand(old);
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        Pay(game, game.Bob, "{1}{U}");
        (await game.ActivateAsync(game.Bob, Ability(source))).Should().BeTrue();
        var leaving = game.Players[leaver];
        var concession = game.Game.ConcedeWhenNextChecked(leaving);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        game.Game.Departures.Should().ContainSingle().Which.Player.Should().BeSameAs(leaving);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        drawn.Select(e => e.Player).Should().Equal(resolves ? [game.Bob] : []);
        discarded.Select(e => e.Card).Should().Equal(resolves ? [old] : []);
        game.Game.Standing.Winner.Should().BeNull();
    }
}
