using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class ActivatedLootLandTests
{
    private const string Agna = "Agna Qel'a";
    private const string Lighthouse = "Desolate Lighthouse";
    private const string Imp = "Stinkweed Imp";

    // CR 121.6, 702.52, 608.2c, 701.9: the returned card is already in hand when the discard is chosen.
    [Theory]
    [InlineData(Agna, "{2}{U}", true)]
    [InlineData(Agna, "{2}{U}", false)]
    [InlineData(Agna, "{2}{U}", true, true)]
    [InlineData(Lighthouse, "{1}{U}{R}", true)]
    [InlineData(Lighthouse, "{1}{U}{R}", false)]
    public async Task DredgeFinishesBeforeTheControllerDiscards(string name, string mana, bool accept, bool factory = false)
    {
        using var game = new TestGame(new TestSeat(Deck:
            ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Memnite", "Grizzly Bears"]));
        var land = factory
            ? game.Place(game.Alice, AgnaQelaFactory.Create(game.Alice))
            : (Permanent)game.Place(game.Alice, name);
        var old = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var imp = game.Place(game.Alice, Imp, ZoneType.Graveyard);
        var library = game.Alice.Zones.Library.GetCards().ToArray();
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueYesNo(accept);
        var selected = accept ? imp : library[0];
        game.Script(game.Alice).QueueFromHand(options => options.Single(card => ReferenceEquals(card, selected)));

        var ability = land.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which;
        ability.Label.Should().Be($"{mana}, {{T}}: Draw a card, then discard a card.");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        land.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("")));
        drawn.Should().BeEmpty();
        discarded.Should().BeEmpty();
        game.Alice.Zones.Hand.GetCards().Should().Equal(old);
        await game.ResolveAsync();

        drawn.Select(e => e.Card).Should().Equal(accept ? [] : new[] { library[0] });
        game.Alice.Zones.Library.GetCards().Should().Equal(library.Skip(accept ? 5 : 1));
        game.Alice.Zones.Hand.GetCards().Should().Equal(old);
        game.Alice.Zones.Graveyard.GetCards().Should().BeEquivalentTo<ICard>(accept ? [.. library.Take(5), imp] : [imp, library[0]]);
        var discard = discarded.Should().ContainSingle().Which;
        discard.Card.Should().BeSameAs(selected);
        discard.Player.Should().BeSameAs(game.Alice);
        discard.WasCost.Should().BeFalse();
        discard.Together.Discards.Should().Equal(discard);
        if (!accept) drawn.Single().Timestamp.Should().BeBefore(discard.Timestamp);

        var decisions = log.Entries.Select(e => e.Decision).Where(d => d is YesNo { Context.SourceName: Imp }
            || d.Context.Reason == DecisionReason.FromHand).ToArray();
        decisions.Should().HaveCount(2).And.OnlyContain(d => d.For == game.Alice);
        decisions[0].Should().BeOfType<YesNo>();
        var choice = decisions[1].Should().BeOfType<ChooseOne<ICard>>().Which;
        choice.Optional.Should().BeFalse();
        choice.Options.Should().BeEquivalentTo([old, selected]);
    }

    [Fact]
    public async Task AWaitingDredgeAnswerLeavesTheHandLibraryAndGraveyardAlone()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes"]));
        var land = game.Place(game.Alice, Agna);
        var old = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var imp = game.Place(game.Alice, Imp, ZoneType.Graveyard);
        var library = game.Alice.Zones.Library.GetCards().ToArray();
        var discarded = game.Record<DiscardedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        var agent = new WaitingDredge();
        game.AddMana(game.Alice, "{2}{U}");
        (await game.ActivateAsync(game.Alice, land.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        game.SetAgent(game.Alice, agent);

        var resolving = game.ResolveAsync();
        try
        {
            (await Task.WhenAny(resolving, agent.Asked.Task)).Should().BeSameAs(agent.Asked.Task);
            (await agent.Asked.Task).Should().Be(Imp);
            resolving.IsCompleted.Should().BeFalse();
            game.Alice.Zones.Library.GetCards().Should().Equal(library);
            game.Alice.Zones.Hand.GetCards().Should().Equal(old);
            game.Alice.Zones.Graveyard.GetCards().Should().Equal(imp);
            drawn.Should().BeEmpty();
            discarded.Should().BeEmpty();
        }
        finally
        {
            agent.Answer.TrySetResult(true);
            await resolving;
        }
        game.Alice.Zones.Library.GetCards().Should().Equal(library.Skip(5));
        discarded.Should().ContainSingle();
        drawn.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscardUsesTheResultOfTheZoneMove(bool prevent)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest", "Island"]));
        var land = game.Place(game.Alice, Lighthouse);
        var chosen = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (i, _) => i.Card == chosen && i.FromZone == ZoneType.Hand && i.ToZone == ZoneType.Graveyard,
            (i, _) => prevent ? null : i with { ToZone = ZoneType.Exile }));
        var discarded = game.Record<DiscardedEvent>();
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueFromHand(chosen);
        game.AddMana(game.Alice, "{1}{U}{R}");
        (await game.ActivateAsync(game.Alice, land.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        chosen.Zone.Should().Be(prevent ? ZoneType.Hand : ZoneType.Exile);
        moves.Should().NotContain(e => e.Card == chosen && e.ToZone == ZoneType.Graveyard);
        if (prevent) discarded.Should().BeEmpty();
        else discarded.Should().ContainSingle(e => e.Card == chosen && !e.WasCost);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APreventedDrawLeavesTheDiscardInstructionInPlace(bool hasHand)
    {
        using var game = new TestGame();
        var land = game.Place(game.Alice, Agna);
        var old = hasHand ? game.Place(game.Alice, "Shock", ZoneType.Hand) : null;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (i, _) => i.Player == game.Alice, (_, _) => null, oneShot: true));
        var discarded = game.Record<DiscardedEvent>();
        game.AddMana(game.Alice, "{2}{U}");
        (await game.ActivateAsync(game.Alice, land.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeFalse();
        game.Alice.Zones.Hand.Count.Should().Be(0);
        if (hasHand) discarded.Should().ContainSingle(e => e.Card == old);
        else discarded.Should().BeEmpty();
    }

    [Fact]
    public async Task ACountReplacementFinishesBothDrawAttemptsBeforeTheOneDiscard()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest", "Island", "Swamp"]));
        var land = game.Place(game.Alice, Lighthouse);
        var old = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var library = game.Alice.Zones.Library.GetCards().ToArray();
        var count = 0;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCountIntent>(
            (i, _) => i.Player == game.Alice,
            (i, _) => { count++; return i with { Count = 2 * i.Count }; }));
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueFromHand(cards =>
        {
            cards.Should().BeEquivalentTo([old, library[0], library[1]]);
            drawn.Select(e => e.Card).Should().Equal(library.Take(2));
            return library[1];
        });
        game.AddMana(game.Alice, "{1}{U}{R}");
        (await game.ActivateAsync(game.Alice, land.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        count.Should().Be(1);
        game.Alice.Zones.Hand.GetCards().Should().Equal(old, library[0]);
        game.Alice.Zones.Library.GetCards().Should().Equal(library[2]);
        discarded.Should().ContainSingle(e => e.Card == library[1]);
    }

    [Fact]
    public async Task ACopyUsesItsOwnControllerAfterTheLandLeaves()
    {
        var seat = new TestSeat(Deck: ["Forest", "Island"]);
        using var game = new TestGame(seat, seat, seat);
        var land = ScenarioKit.Steal(game, game.Alice, game.Bob, Lighthouse);
        var bobsCard = game.Place(game.Bob, "Shock", ZoneType.Hand);
        var carolsCard = game.Place(game.Carol, "Memnite", ZoneType.Hand);
        game.Script(game.Bob).QueueFromHand(bobsCard);
        game.Script(game.Carol).QueueFromHand(carolsCard);
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        game.AddMana(game.Bob, "{1}{U}{R}");
        (await game.ActivateAsync(game.Bob, land.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        var stacked = Assert.IsType<StackActivation>(game.Services.Stack.Top);
        OntoTheStack.CopyActivation(game.Services.Stack, stacked, game.Carol, game.Services.EventBus);
        game.Services.Zones.MoveCard(land, ZoneType.Battlefield, ZoneType.Exile);
        await game.ResolveAsync();

        drawn.Select(e => e.Player).Should().Equal(game.Carol, game.Bob);
        discarded.Select(e => e.Card).Should().Equal(carolsCard, bobsCard);
        discarded[0].Together.Should().NotBeSameAs(discarded[1].Together);
        game.Alice.Zones.Library.Count.Should().Be(2);
        land.Zone.Should().Be(ZoneType.Exile);
    }

    private sealed class WaitingDredge : StubAgent, IPlayerAgent
    {
        public TaskCompletionSource<string?> Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) => Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            Asked.TrySetResult(sourceCardName);
            return Answer.Task.WaitAsync(ct);
        }
    }
}
