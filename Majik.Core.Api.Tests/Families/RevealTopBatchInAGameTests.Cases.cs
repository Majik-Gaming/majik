using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RevealTopBatchInAGameTests
{
    private static QuantityDef Nonlands() => new QuantityDef.RevealedTopCount(RevealedTopFilter.Nonland);
    private static QuantityDef Maximum() => new QuantityDef.RevealedTopMaxManaValue();
    private static EffectDef GainCount() => new EffectDef.GainLife(Nonlands());
    private static EffectDef GainMaximum() => new EffectDef.GainLife(Maximum());
    private static EffectDef Reveal(EffectDef then) => new EffectDef.RevealTopBatch(then);

    [Theory]
    [InlineData("Fire // Ice", 1, 4)]
    [InlineData("Hydroid Krasis", 1, 2)]
    [InlineData("Bonecrusher Giant", 1, 3)]
    [InlineData("Dryad Arbor", 0, 0)]
    [InlineData("Westvale Abbey // Ormendahl, Profane Prince", 0, 0)]
    [InlineData("Valki, God of Lies // Tibalt, Cosmic Impostor", 1, 2)]
    public async Task CountsAndMaximumUseCharacteristicValuesInTheLibrary(string top, int count, int maximum)
    {
        using var game = new TestGame(new(Deck: [top]), new(Deck: ["Forest"]));
        var revealed = game.Record<CardRevealedEvent>();
        var life = game.Record<LifeChangedEvent>();

        await Cast(game, Reveal(new EffectDef.Sequence(Seq.Of(GainCount(), GainMaximum()))));
        await game.ResolveAsync();

        Assert.Equal(2, revealed.Count);
        Assert.Equal(new[] { count, maximum }.Where(value => value > 0),
            life.Select(e => e.NewLife - e.PreviousLife));
        foreach (var e in revealed)
        {
            Assert.Equal(ZoneType.Library, e.Card.Zone);
            Assert.False(SeatCardView.Of(game.Alice, e.Card).MayKnowFace);
        }
    }

    [Fact]
    public async Task AFrontFaceLandDoesNotReadItsPricedCreatureBack()
    {
        using var game = new TestGame(new(Deck: ["Forest"]));
        var land = CardDefinition.Land("Fixture Grove").Build();
        var creature = CardDefinition.Creature("Fixture Giant", "{7}", 7, 7).Build();
        var fronts = new CardDefinition("Fixture Grove // Fixture Giant", Layout.ModalDfc,
            Seq.Of(land.Faces[0], creature.Faces[0]));
        var top = game.Place(game.Bob, DefinitionBuild.Build(fronts, game.Bob), ZoneType.Library);
        var events = game.Record<CardRevealedEvent>();

        await Cast(game, Reveal(new EffectDef.Sequence(Seq.Of(GainCount(), GainMaximum()))));
        await game.ResolveAsync();

        Assert.Same(top, events[1].Card);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEmptyLibraryRevealsNothingAndOnlyLosesIfItDraws(bool draw)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new(Deck: ["Forest"]));
        var reveals = game.Record<CardRevealedEvent>();
        var effect = draw ? new EffectDef.Sequence(Seq.Of(DrawEach(), GainMaximum())) : GainMaximum();

        await Cast(game, Reveal(effect));
        await game.ResolveAsync();

        Assert.Equal(new[] { game.Alice, game.Carol }, reveals.Select(e => e.Player));
        Assert.Equal(draw, game.Bob.HasLost);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task AnEmptyBatchReturnsZeroAndSkipsAPlayerWhoAlreadyLeft()
    {
        using var game = new TestGame(carol: new(Deck: ["Air Elemental"]));
        var reveals = game.Record<CardRevealedEvent>();
        game.Game.Leave(game.Carol, LeaveReason.Conceded);

        await Cast(game, Reveal(new EffectDef.Sequence(Seq.Of(GainCount(), GainMaximum()))));
        await game.ResolveAsync();

        Assert.Empty(reveals);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.False(game.Alice.HasLost);
        Assert.False(game.Bob.HasLost);
    }

    [Fact]
    public async Task AShuffleDuringTheDrawEndsSightAndLeavesTheSavedMaximum()
    {
        using var game = new TestGame(new(Deck: ["Air Elemental", "Mountain"]), new(Deck: ["Forest"]));
        var library = game.Alice.Zones.Library;
        var top = Assert.IsAssignableFrom<Card>(library.CardsView[0]);
        var next = library.CardsView[1];
        var oldRef = top.Ref;
        var checkedShuffle = false;
        var reveals = game.Record<CardRevealedEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (draw, _) => draw.Player == game.Alice,
            (draw, _) =>
            {
                Assert.True(SeatCardView.Of(game.Bob, top).MayKnowFace);
                LibraryShuffle.ShuffleLibrary(game.Alice, "test draw replacement");
                Assert.NotEqual(oldRef, top.Ref);
                Assert.False(SeatCardView.Of(game.Bob, top).MayKnowFace);
                Assert.False(SeatCardView.Of(game.Bob, next).MayKnowFace);
                checkedShuffle = true;
                return draw;
            }, oneShot: true));

        await Cast(game, Reveal(new EffectDef.Sequence(Seq.Of(DrawEach(), GainMaximum()))));
        await game.ResolveAsync();

        Assert.True(checkedShuffle);
        Assert.Equal(2, reveals.Count);
        Assert.Equal(25, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task ATopPlayedRevealedIsRevealedAgainAndOnlyThatLibraryShowsItsNextCard()
    {
        using var game = new TestGame(new(Deck: ["Air Elemental", "Mountain"]), new(Deck: ["Forest", "Island"]));
        game.Place(game.Alice, "Oracle of Mul Daya");
        var aliceNext = game.Alice.Zones.Library.CardsView[1];
        var bobNext = game.Bob.Zones.Library.CardsView[1];
        var reveals = game.Record<CardRevealedEvent>();

        await Cast(game, Reveal(new EffectDef.Sequence(Seq.Of(DrawEach(), GainMaximum()))));
        await game.ResolveAsync();

        Assert.Equal(new[] { game.Alice, game.Bob }, reveals.Select(e => e.Player));
        Assert.Equal(25, game.Alice.LifeTotal);
        Assert.True(SeatCardView.Of(game.Bob, aliceNext).MayKnowFace);
        Assert.False(SeatCardView.Of(game.Alice, bobNext).MayKnowFace);
        Assert.False(SeatCardView.Of(game.Bob, bobNext).MayKnowFace);
    }

    [Fact]
    public async Task ACopyAndItsOriginalSeeDifferentTopsInTheLiveGameAndNestedFork()
    {
        using var game = new TestGame(new(Deck: ["Air Elemental", "Forest"]), new(Deck: ["Forest", "Grizzly Bears"]));
        await Cast(game, Reveal(new EffectDef.Sequence(Seq.Of(DrawEach(), GainMaximum()))));
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Bob);
        var events = game.Record<CardRevealedEvent>();
        var first = Fork(game.Players, game.Services.Stack, game.Services.TurnState);
        var nested = Fork(first.State.Players, first.State.Stack!, first.Game.Services.TurnState);
        Assert.Empty(nested.State.StackCopyIssues);

        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();

        Assert.Equal(new[] { 22, 25 }, nested.State.Players.Select(player => player.LifeTotal));
        Assert.Equal(new[] { 20, 20 }, game.Players.Select(player => player.LifeTotal));
        Assert.Empty(events);

        await game.ResolveAsync();

        Assert.Equal(new[] { 22, 25 }, game.Players.Select(player => player.LifeTotal));
        Assert.Equal(new[] { "Air Elemental", "Forest", "Forest", "Grizzly Bears" }, events.Select(e => e.Card.Name));
    }

    [Fact]
    public async Task AStolenSourceCanBlinkWhileItsRevealAbilityWaits()
    {
        using var game = new TestGame(new(Deck: ["Air Elemental"]), new(Deck: ["Forest"]), new(Deck: ["Forest"]));
        var frame = new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.BeginningOfCombat), Reveal(GainMaximum()));
        var fixture = CardDefinition.Creature("Fixture Watcher", "{1}", 1, 1).WithAbility(frame).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice));
        source.ChangeController(game.Bob);
        game.SetTurn(game.Bob);
        game.Services.EventBus.Publish(new StepStartedEvent(StepStateType.BeginningOfCombat, game.Bob));
        game.Services.Triggers.PutPendingTriggersOnStack(game.Bob);
        var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(game.Bob, trigger.Controller);
        var oldRef = source.Ref;
        game.Leave(source, ZoneType.Exile);
        game.Services.Zones.MoveCardTo(source, ZoneType.Battlefield);

        await game.ResolveAsync();

        Assert.NotEqual(oldRef, source.Ref);
        Assert.Equal(new[] { 20, 25, 20 }, game.Players.Select(player => player.LifeTotal));
    }

    [Fact]
    public void TheCommonClauseReadsAndWritesItsContinuationAndRejectsDifferentParticipantsAndSizes()
    {
        var effect = Assert.IsType<EffectDef.RevealTopBatch>(
            EffectDef.RevealTopBatch.Read("each player reveals the top card of their library",
                new EffectDef.Sequence(Seq.Of(DrawEach(), GainCount(), GainMaximum()))));
        Assert.Equal("Each player reveals the top card of their library", EffectDef.RevealTopBatch.Words);
        var expected = "new EffectDef.RevealTopBatch(new EffectDef.Sequence(Seq.Of<EffectDef>("
            + "new EffectDef.PlayersDraw(new Drawers.Each(DamagedPlayers.Each), new QuantityDef.Fixed(1)),\n                "
            + "new EffectDef.GainLife(new QuantityDef.RevealedTopCount(RevealedTopFilter.Nonland)),\n                "
            + "new EffectDef.GainLife(new QuantityDef.RevealedTopMaxManaValue()))))";
        Assert.Equal(expected, effect.SourceIn(new DefinitionSourceWriter(SpellName)));
        Assert.Null(EffectDef.RevealTopBatch.Read("Each opponent reveals the top card of their library", effect.Then));
        Assert.Null(EffectDef.RevealTopBatch.Read("Each player reveals the top two cards of their library", effect.Then));
        Assert.Null(EffectDef.RevealTopBatch.Read("Each player looks at the top card of their library", effect.Then));
        Assert.Null(EffectDef.RevealTopBatch.Read(EffectDef.RevealTopBatch.Words + " and casts it", effect.Then));
    }

    [Fact]
    public void LocalContextDerivativesPreserveTheBatchAndAnInnerBatchCanShadowIt()
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears"]));
        var card = Assert.IsAssignableFrom<Card>(game.Alice.Zones.Library.CardsView[0]);
        var baseContext = new EffectContext(ResolutionContext.For(game.Alice, null, game.Context(), null), card);
        var votes = new VoteTally(["A"], [new(game.Bob, "A")]);
        var facts = new RevealedTopCard(card.Ref, game.Alice.Id, IsLand: false, IsCreature: true, ManaValue: 2);
        var outer = baseContext.WithRevealedTopCards([facts]);

        var derived = outer.WithDiscoveredManaValue(3).WithVotes(votes).WithChosenPlayer(game.Bob)
            .ForTargetlessPlayer(game.Bob).WithX(4).ForMode(1, 0, 0);
        var inner = derived.WithRevealedTopCards([]);

        Assert.Equal(facts, Assert.Single(derived.RevealedTopCards));
        Assert.Equal(1, new QuantityDef.RevealedTopCount(RevealedTopFilter.Any).Evaluate(derived));
        Assert.Equal(1, new QuantityDef.RevealedTopCount(RevealedTopFilter.Creature).Evaluate(derived));
        Assert.Equal(2, Maximum().Evaluate(derived));
        Assert.Equal(4, derived.X);
        Assert.Equal(3, derived.DiscoveredManaValue);
        Assert.Same(votes, derived.Votes);
        Assert.Same(game.Bob, derived.ChosenPlayer);
        Assert.Same(game.Bob, derived.Controller);
        Assert.Equal(1, Assert.Single(derived.ChosenModes));
        Assert.Equal(0, Maximum().Evaluate(inner));
        Assert.Empty(baseContext.RevealedTopCards);
        Assert.Equal(facts, Assert.Single(outer.RevealedTopCards));
    }

    private static async Task Cast(TestGame game, EffectDef effect)
    {
        var card = DefinitionBuild.Build(Definition(effect), game.Alice);
        game.Place(game.Alice, card, ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, card));
    }

    private static SandboxGame Fork(IReadOnlyList<Majik.Core.Players.Player> players, Majik.Core.Stack.Stack stack,
        TurnState turn) => SandboxGame.From(players, new GameRandom(66), _ => new ScriptedAgent { PlainAnswers = true },
        stack, turn);
}
