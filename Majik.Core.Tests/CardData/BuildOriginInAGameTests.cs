using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #6099 — real games: a registration made as a card is built says which card it is, in every zone the card
/// can be in, for a copy of the game and a copy of that copy, for a permanent that becomes a copy of another
/// card (CR 707.2), and a rule of the game that a card only introduces (CR 122.1h) has no card. The pool
/// guard is <see cref="BuildOriginGuardTests"/>.
/// </summary>
[Trait("Category", "Guard")]
public sealed class BuildOriginInAGameTests
{
    private static List<object> MadeFor(TestGame game, Card card) =>
        [.. game.Services.Replacements.All.Where(r => ReferenceEquals(game.Services.Replacements.MadeFor(r), card))];

    private static IEnumerable<object> Standing(TestGame game) =>
        game.Services.Replacements.All.Where(r => !game.Services.Wiring.Contains(r));

    // CR 614.1c — "enters tapped" is how a card enters, made as it is built.
    [Fact]
    public void TwoCopiesOfTheSameTappedLand_InOneLibrary_EachNameTheirOwnCard()
    {
        using var game = new TestGame();
        var first = game.Place(game.Alice, "Tranquil Cove", ZoneType.Library);
        var second = game.Place(game.Alice, "Tranquil Cove", ZoneType.Library);

        var ofFirst = MadeFor(game, first);
        var ofSecond = MadeFor(game, second);
        ofFirst.Should().NotBeEmpty("the first land's entry replacement says whose it is");
        ofSecond.Should().NotBeEmpty("the second land's entry replacement says whose it is");
        ofFirst.Intersect(ofSecond, ReferenceEqualityComparer.Instance).Should().BeEmpty("each land has its own replacement");
        Standing(game).Should().OnlyContain(r => game.Services.Replacements.MadeFor(r) != null);
    }

    // CR 702.52a (dredge from the graveyard), 614.12 (a choice as it enters): wherever the card is.
    [Theory]
    [InlineData("Stinkweed Imp", ZoneType.Hand)]
    [InlineData("Stinkweed Imp", ZoneType.Library)]
    [InlineData("Stinkweed Imp", ZoneType.Graveyard)]
    [InlineData("Life from the Loam", ZoneType.Hand)]
    [InlineData("Life from the Loam", ZoneType.Library)]
    [InlineData("Life from the Loam", ZoneType.Graveyard)]
    [InlineData("Metallic Mimic", ZoneType.Hand)]
    [InlineData("Metallic Mimic", ZoneType.Library)]
    [InlineData("Metallic Mimic", ZoneType.Graveyard)]
    public void WhatACardDoesFromAnotherZone_NamesTheCardWhereverItIs(string name, ZoneType zone)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, zone);

        MadeFor(game, card).Should().NotBeEmpty($"{name}'s replacement is its own in the {zone}");
        Standing(game).Should().OnlyContain(r => game.Services.Replacements.MadeFor(r) != null);
    }

    // CR 712.6: a card of two faces registers on the one physical card, whichever face a registration is for.
    [Fact]
    public void BothFacesOfAModalLandAndOfATransformingCard_NameThePhysicalCard()
    {
        var cards = new Dictionary<Layout, int>();
        var faces = new HashSet<int>();
        foreach (var name in BuildOriginGuardTests.PoolNames())
        {
            using var game = new TestGame();
            var card = (Card)game.Game.CreateCard(game.Alice, name);
            if (card.PrintedDefinition is not { Faces.Count: 2 } print) continue;
            var registered = Standing(game).ToList();
            foreach (var replacement in registered)
            {
                game.Services.Replacements.MadeFor(replacement).Should().BeSameAs(card, $"{name}'s registrations are on the physical card");
                if (replacement is not IFaceReplacement face) continue;
                face.Source.Should().BeSameAs(card, $"{name}'s face {face.FaceOrdinal} registers on the physical card");
                faces.Add(face.FaceOrdinal);
            }
            if (registered.Count > 0) cards[print.Layout] = cards.GetValueOrDefault(print.Layout) + 1;
        }

        cards.Keys.Should().Contain(Layout.ModalDfc).And.Contain(Layout.Transform);
        faces.Should().BeEquivalentTo([0, 1]);
    }

    [Fact]
    public void ABackFaceBuiltDirectlyForACopy_OwnsItsEntryReplacement()
    {
        using var game = new TestGame();
        var front = (Card)game.Game.CreateCard(game.Alice, "Bala Ged Recovery // Bala Ged Sanctuary");
        var land = (Card)front.MdfcState!.CastableBackFace!.BuildCard(game.Alice, game.Services.Replacements);
        MadeFor(game, land).Should().NotBeEmpty();
    }

    // CR 122.1h: a rule of the game that a card only introduces. The first card built that mentions it does not own it.
    [Fact]
    public void Finality_IsTheGamesNotTheCardThatWasBuiltFirst_AndOutlastsIt()
    {
        using var game = new TestGame();
        var bus = game.Services.Replacements;
        var emperor = game.Place(game.Alice, "Emperor of Bones", ZoneType.Library);
        var zoraline = game.Place(game.Alice, "Zoraline, Cosmos Caller", ZoneType.Library);

        var ofTheGame = Standing(game).Where(bus.IsOfTheGame).ToList();
        ofTheGame.Should().ContainSingle("two cards mention finality, and the rule is registered once");
        bus.MadeFor(ofTheGame[0]).Should().BeNull("a rule of the game has no card");
        MadeFor(game, emperor).Should().NotContain(ofTheGame[0]);
        MadeFor(game, zoraline).Should().NotContain(ofTheGame[0]);

        // Emperor of Bones goes back to the library: the rule stays, and exiles what has a finality counter.
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        bear.Counters.Add(CounterType.Finality, 1);
        bear.TakeDamage(5);
        game.Services.StateBasedActions.CheckStateBasedActions([game.Alice], new ICard[] { bear });
        bear.Zone.Should().Be(ZoneType.Exile);
    }

    // The game's finality rule is carried by a copy of the game, and is the copy's as it is the game's.
    [Fact]
    public void ACopyOfTheGame_AndACopyOfThatCopy_KeepTheRecord_BoundToTheirOwnCards()
    {
        using var game = new TestGame(carol: new());
        var land = game.Place(game.Alice, "Tranquil Cove", ZoneType.Library);
        var imp = game.Place(game.Bob, "Stinkweed Imp", ZoneType.Graveyard);
        var emissary = game.Place(game.Carol, "Serra's Emissary", ZoneType.Hand);
        game.Place(game.Alice, "Emperor of Bones", ZoneType.Library);
        var source = new[] { land, imp, emissary }.ToDictionary(card => card.InstanceId);

        var copy = GameStateCloner.Clone([game.Alice, game.Bob, game.Carol]);
        AssertBound(game.Services, copy, source);

        var again = GameStateCloner.Clone(copy.Players);
        AssertBound(copy.Players[0].Game!.Services, again, copy.Players.SelectMany(p => AllCards(p)).ToDictionary(card => card.InstanceId));

        static IEnumerable<Card> AllCards(Player player) => new[]
        {
            ZoneType.Hand, ZoneType.Library, ZoneType.Graveyard, ZoneType.Battlefield, ZoneType.Exile,
        }.SelectMany(zone => player.Zones.GetZone(zone)!.CardsView.OfType<Card>());

        void AssertBound(GameServices from, ClonedGame to, IReadOnlyDictionary<Guid, Card> cards)
        {
            var services = to.Players[0].Game!.Services;
            var bus = services.Replacements;
            var carried = bus.All.Where(r => !services.Wiring.Contains(r)).ToList();
            carried.Count.Should().Be(from.Replacements.All.Count(r => !from.Wiring.Contains(r)));
            var named = carried.Where(r => bus.MadeFor(r) is not null).ToList();
            named.Should().HaveCount(carried.Count - 1, "only finality has no card");
            foreach (var replacement in named)
            {
                var card = bus.MadeFor(replacement)!;
                to.CardMap[card.InstanceId].Should().BeSameAs(card, "the record is the copy's card");
                cards[card.InstanceId].Should().NotBeSameAs(card, "never the source game's card");
            }
            carried.Count(bus.IsOfTheGame).Should().Be(1, "finality is the copy's own rule too");

            var handlers = ((EventBus)services.EventBus).HandlersMadeFor().Where(h => h.Card is not null).ToList();
            handlers.Should().NotBeEmpty("Serra's Emissary subscribes as it is built");
            foreach (var (_, _, card) in handlers)
            {
                to.CardMap[card!.InstanceId].Should().BeSameAs(card);
                cards[card.InstanceId].Should().NotBeSameAs(card);
            }
        }
    }

    // CR 707.2, 707.5: what a permanent that becomes a copy registers is the copying permanent's.
    [Theory]
    [InlineData("Star Pupil", true, false)]
    [InlineData("Dauntless Bodyguard", true, false)]
    [InlineData("Bloodsoaked Champion", false, true)]
    public async Task ACloneThatEntersAsACopy_RegistersWhatTheCopiedCardRegisters_AsItsOwn(string copied, bool replacements, bool handlers)
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Alice, copied);
        var bus = (EventBus)game.Services.EventBus;
        var clone = (Card)game.Game.CreateCard(game.Alice, "Clone");
        var replacementsBuilt = game.Services.Replacements.All.ToHashSet(ReferenceEqualityComparer.Instance);
        var handlersBuilt = bus.TypedHandlers().Select(h => (object)h.Handler).ToHashSet(ReferenceEqualityComparer.Instance);

        await game.EnterAsync(game.Alice, clone);

        var gifts = game.Services.Replacements.All.Where(r => !replacementsBuilt.Contains(r)).ToList();
        if (replacements) gifts.Should().NotBeEmpty($"the Clone copied {copied}, which enters with counters");
        gifts.Should().OnlyContain(r => ReferenceEquals(game.Services.Replacements.MadeFor(r), clone));
        var subscribed = bus.HandlersMadeFor().Where(h => !handlersBuilt.Contains(h.Handler)).ToList();
        if (handlers) subscribed.Should().NotBeEmpty($"the Clone copied {copied}, which subscribes as it is built");
        subscribed.Should().OnlyContain(h => ReferenceEquals(h.Card, clone));
    }

    [Fact]
    public void SharedHandlers_KeepTheirSubscriptionOrderAcrossNestedBuildsAndRemoval()
    {
        using var game = new TestGame();
        var bus = (EventBus)game.Services.EventBus;
        var outer = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var inner = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        Action<StepStartedEvent> same = static _ => { };
        Func<StepStartedEvent, Task> asyncHandler = static _ => Task.CompletedTask;
        Card?[] Owners(Delegate handler) => bus.HandlersMadeFor()
            .Where(h => ReferenceEquals(h.Handler, handler)).Select(h => h.Card).ToArray();

        bus.Subscribe(same);
        using (var first = BuildOrigin.Begin(null, bus))
        {
            bus.Subscribe(same);
            bus.Subscribe(asyncHandler);
            using (var second = BuildOrigin.Begin(null, bus))
            {
                bus.Subscribe(same);
                bus.Unsubscribe(asyncHandler);
                bus.Subscribe(asyncHandler);
                second.Stamp(inner);
            }
            first.Stamp(outer);
        }
        Owners(same).Should().Equal(null, outer, inner);
        Owners(asyncHandler).Should().Equal(inner);
        bus.Unsubscribe(same);
        Owners(same).Should().Equal(outer, inner);
        bus.MadeFor(same).Should().BeSameAs(outer);
        bus.Unsubscribe(same);
        Owners(same).Should().Equal(inner);
        bus.Unsubscribe(asyncHandler);
        bus.Unsubscribe(same);
        bus.OriginCount.Should().Be(0);
    }

    // A build that throws leaves no open recording: the next build is recorded rightly.
    [Fact]
    public void ABuildThatThrows_LeavesNoOpenRecording_AndTheNextBuildIsRecordedRightly()
    {
        using var game = new TestGame();
        var bus = (EventBus)game.Services.EventBus;
        var face = NamedCardFactory.DefinitionOf("Atog")!.Faces[0];
        var refused = new CardDefinition("Fixture Two Faced", Layout.Normal, Seq.Of(face, face));

        var build = () => DefinitionBuild.Build(refused, game.Alice);
        build.Should().Throw<NotSupportedException>();
        bus.IsRecordingABuild.Should().BeFalse();

        var elsewhere = new Action<StepStartedEvent>(_ => { });
        bus.Subscribe(elsewhere);
        bus.MadeFor(elsewhere).Should().BeNull("a subscription made outside a build is no card's");

        var emissary = game.Place(game.Alice, "Serra's Emissary", ZoneType.Library);
        bus.HandlersMadeFor().Where(h => ReferenceEquals(h.Card, emissary)).Should().NotBeEmpty();
        bus.IsRecordingABuild.Should().BeFalse();
    }

    // CR 611.2: what a resolving spell registers is no card's. Once it has gone, nothing is left behind.
    [Fact]
    public void WhatAResolutionRegisters_HasNoCard()
    {
        using var game = new TestGame();
        var bus = game.Services.Replacements;
        var before = bus.OriginCount;
        var shield = new LambdaReplacement<ZoneMoveIntent>((_, _) => false, (intent, _) => intent);
        bus.Register(shield);
        var handler = new Action<StepStartedEvent>(_ => { });
        game.Services.EventBus.Subscribe(handler);

        bus.MadeFor(shield).Should().BeNull();
        bus.IsOfTheGame(shield).Should().BeFalse();
        ((EventBus)game.Services.EventBus).MadeFor(handler).Should().BeNull();
        bus.OriginCount.Should().Be(before);
    }

    // CR 614, 514.2: once-only and end-of-turn replacements expire and leave no record behind.
    [Fact]
    public void OnceOnlyAndEndOfTurnReplacements_ExpireAndLeaveNoRecordBehind()
    {
        using var game = new TestGame();
        var bus = game.Services.Replacements;
        var card = (Card)game.Game.CreateCard(game.Alice, "Grizzly Bears");
        var before = bus.OriginCount;

        var once = new LambdaReplacement<ZoneMoveIntent>((_, _) => true, (intent, _) => intent, oneShot: true);
        bus.RegisterFor(card, once);
        bus.MadeFor(once).Should().BeSameAs(card);
        bus.Apply(new ZoneMoveIntent(card, ZoneType.Hand, ZoneType.Library, game.Alice)).Should().NotBeNull();
        bus.All.Should().NotContain(once);
        bus.OriginCount.Should().Be(before, "a replacement that is used up has no record");

        var turn = new ExpiringShield();
        bus.RegisterFor(card, turn);
        bus.MadeFor(turn).Should().BeSameAs(card);
        bus.ExpireEndOfTurn();
        bus.All.Should().NotContain(turn);
        bus.OriginCount.Should().Be(before);

        var removed = new LambdaReplacement<ZoneMoveIntent>((_, _) => false, (intent, _) => intent);
        bus.RegisterFor(card, removed);
        bus.Unregister(removed);
        bus.OriginCount.Should().Be(before);
    }

    // CR 734.1: a one-shot replacement a cost used and that is taken back is the same card's again.
    [Fact]
    public void AOneShotReplacementThatACostUsedAndTookBack_IsTheSameCardsAgain()
    {
        using var game = new TestGame();
        var bus = game.Services.Replacements;
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var once = new LambdaReplacement<ZoneMoveIntent>((_, _) => true, (intent, _) => intent, oneShot: true);
        bus.RegisterFor(card, once);
        var used = new List<ReplacementBus.Spent>();
        bus.UsedSince = used;

        bus.Apply(new ZoneMoveIntent(card, ZoneType.Hand, ZoneType.Library, game.Alice));
        used.Single().Effect.Should().BeSameAs(once);
        bus.MadeFor(once).Should().BeNull("the payment alone holds the undo record");
        var copy = GameStateCloner.Clone(game.Players);
        var other = copy.Players[0].Game!.Services.Replacements;
        var spent = other.UsedSince!.Single();
        spent.Effect.Should().NotBeSameAs(once);
        spent.Card.Should().BeSameAs(copy.CardMap[card.InstanceId]);
        other.Resume(spent);
        other.MadeFor(spent.Effect).Should().BeSameAs(spent.Card);
        bus.MadeFor(once).Should().BeNull();
        bus.UsedSince = null;
        foreach (var effect in used) bus.Resume(effect);

        bus.All.Should().Contain(once);
        bus.MadeFor(once).Should().BeSameAs(card);
    }

    // CR 108.4, 800.4a: a card Bob controls and Alice owns is still Alice's card, and still is when she leaves.
    [Fact]
    public async Task AStolenCard_AndItsOwnerConceding_KeepTheRecordOfThePhysicalCard()
    {
        using var game = new TestGame(carol: new());
        var land = game.Place(game.Alice, "Tranquil Cove", ZoneType.Battlefield);
        var bus = game.Services.Replacements;
        var mine = MadeFor(game, land);
        mine.Should().NotBeEmpty();

        land.ChangeController(game.Bob);
        MadeFor(game, land).Should().BeEquivalentTo(mine, "a control change does not make it Bob's card");

        var conceded = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await conceded;

        game.Alice.HasLost.Should().BeTrue();
        foreach (var replacement in bus.All)
            if (bus.MadeFor(replacement) is { } card)
                card.Owner.Should().NotBeNull("what is recorded is a card of the game's");
    }

    private sealed class ExpiringShield : IReplacementEffect<ZoneMoveIntent>, IEndOfTurnExpirable
    {
        public bool ExpiresAtEndOfTurn => true;
        public bool OneShot => false;
        public object? Tag => null;
        public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) => false;
        public ZoneMoveIntent? Replace(ZoneMoveIntent intent, IReadOnlyList<object> history) => intent;
    }
}
