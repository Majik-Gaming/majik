using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Abilities;

/// <summary>
/// CR 702.75a, hideaway, played in real games: the keyword on a land (Mosswort Bridge, Hideaway 4) and on a
/// creature with two instances (Evercoat Ursine, "Hideaway 3, hideaway 3"). The hidden-information proof (what a seat
/// that may not look can read) is in <c>HideawayInAGameTests</c> in the API tests.
/// </summary>
[Trait("NotAGuard", "Unit tests of the hideaway keyword in real games")]
public sealed class HideawayTests
{
    private static readonly string[] SixLands = ["Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes"];
    private const string Bridge = "Mosswort Bridge";

    private static TestSeat Library(params string[] names) => new(Deck: names);

    private static List<ICard> LibraryOf(Player player) => player.Zones.Library.GetCards().ToList();

    private static IEnumerable<ICard> Exiled(Player player) => player.Zones.Exile.GetCards();

    [Fact]
    public async Task ExilesOneOfTheTopFourFaceDownLinksItAndPutsTheRestOnTheBottom()
    {
        using var game = new TestGame(alice: Library(SixLands));
        var top = LibraryOf(game.Alice).Take(4).ToList();
        var below = LibraryOf(game.Alice).Skip(4).ToList();
        var chosen = top[2];
        IReadOnlyList<ICard>? shown = null;
        game.Script(game.Alice).QueueFromRevealed((revealed, eligible) =>
        {
            shown = revealed;
            eligible.Should().Equal(revealed, "any of the cards looked at may be exiled");
            return chosen;
        });

        var bridge = game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();

        shown.Should().Equal(top, "the top four are looked at, in order");
        Exiled(game.Alice).Should().ContainSingle().Which.Should().BeSameAs(chosen);
        ((Card)chosen).IsExiledFaceDown.Should().BeTrue();
        LibraryOf(game.Alice).Should().HaveCount(5);
        LibraryOf(game.Alice).Take(2).Should().Equal(below, "the cards below the top four stay on top of those put back");
        LibraryOf(game.Alice).Skip(2).Should().BeEquivalentTo(top.Where(card => card != chosen));
        bridge.ExiledBy(bridge.Ref).Should().ContainSingle().Which.Should().BeSameAs(chosen);
        game.Alice.Zones.Library.GetCards().Skip(2).Should().OnlyContain(card => card.Zone == ZoneType.Library);
    }

    [Fact]
    public async Task AnAnswerOutsideTheCardsLookedAtExilesTheFirstOfThemAndNothingElse()
    {
        using var game = new TestGame(alice: Library(SixLands));
        var top = LibraryOf(game.Alice).Take(4).ToList();
        var notLookedAt = LibraryOf(game.Alice)[5];
        game.Script(game.Alice).QueueFromRevealed((_, _) => notLookedAt);

        game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();

        Exiled(game.Alice).Should().ContainSingle().Which.Should().BeSameAs(top[0]);
        notLookedAt.Zone.Should().Be(ZoneType.Library, "a card that was not looked at is never exiled");
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(1, 0)]
    public async Task ALibraryOfFewerThanFourIsLookedAtWhole(int cards, int remaining)
    {
        using var game = new TestGame(alice: Library(SixLands.Take(cards).ToArray()));
        var all = LibraryOf(game.Alice);
        var asked = 0;
        game.Script(game.Alice).QueueFromRevealed((revealed, _) =>
        {
            asked++;
            revealed.Should().Equal(all);
            return all[0];
        });

        game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();

        asked.Should().Be(1);
        Exiled(game.Alice).Should().ContainSingle().Which.Should().BeSameAs(all[0]);
        LibraryOf(game.Alice).Should().HaveCount(remaining);
    }

    [Fact]
    public async Task AnEmptyLibraryAsksNothingAndExilesNothing()
    {
        using var game = new TestGame();
        var asked = 0;
        game.Script(game.Alice).QueueFromRevealed((_, _) => { asked++; return null; });

        var bridge = game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();

        asked.Should().Be(0);
        Exiled(game.Alice).Should().BeEmpty();
        bridge.ExiledBy(bridge.Ref).Should().BeEmpty();
    }

    private static async Task<string[]> BottomOrderForSeed(int seed)
    {
        using var game = new TestGame(alice: Library("Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Forest", "Island"), seed: seed);
        game.Script(game.Alice).QueueFromRevealed((revealed, _) => revealed[0]);
        game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();
        return LibraryOf(game.Alice).Select(card => card.Name).ToArray();
    }

    [Fact]
    public async Task TheBottomOrderIsTheGamesSeededRandomOrder()
    {
        (await BottomOrderForSeed(7)).Should().Equal(await BottomOrderForSeed(7), "the same seed puts them in the same order");
        var orders = new HashSet<string>();
        for (var seed = 1; seed <= 12; seed++)
        {
            var order = await BottomOrderForSeed(seed);
            order.Should().HaveCount(7);
            order.Take(4).Should().Equal("Plains", "Wastes", "Forest", "Island");
            orders.Add(string.Join(",", order.Skip(4)));
        }

        orders.Should().HaveCountGreaterThan(1, "the order is random, not fixed");
    }

    [Fact]
    public async Task EveryPlayerWhoHasControlledThePermanentMayLookAndAnotherNever()
    {
        using var game = new TestGame(alice: Library(SixLands), carol: new TestSeat());
        var chosen = LibraryOf(game.Alice)[0];
        game.Script(game.Alice).QueueFromRevealed(chosen);
        var bridge = game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();
        var card = (Card)chosen;
        card.MayLookAtFaceDownExile(game.Alice).Should().BeTrue();
        card.MayLookAtFaceDownExile(game.Bob).Should().BeFalse();
        card.MayLookAtFaceDownExile(game.Carol).Should().BeFalse();

        bridge.ChangeController(game.Bob);
        card.MayLookAtFaceDownExile(game.Bob).Should().BeTrue("a player who controls the permanent may look at it");
        card.MayLookAtFaceDownExile(game.Alice).Should().BeTrue("a player who has controlled it still may");
        card.MayLookAtFaceDownExile(game.Carol).Should().BeFalse();

        bridge.ChangeController(game.Alice);
        card.MayLookAtFaceDownExile(game.Bob).Should().BeTrue("control ending does not end the right");
        card.MayLookAtFaceDownExile(game.Carol).Should().BeFalse();
        card.FaceDownExileLookers.Should().BeEquivalentTo([game.Alice, game.Bob]);
    }

    [Fact]
    public async Task AControllerWhoTakesTheLandBeforeTheTriggerResolvesMayLookToo()
    {
        using var game = new TestGame(alice: Library(SixLands));
        var chosen = LibraryOf(game.Alice)[0];
        game.Script(game.Alice).QueueFromRevealed(chosen);
        var bridge = game.Enter(game.Alice, Bridge);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            bridge.ChangeController(game.Bob);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        var card = (Card)chosen;
        card.MayLookAtFaceDownExile(game.Alice).Should().BeTrue("Alice chose it: the trigger is hers");
        card.MayLookAtFaceDownExile(game.Bob).Should().BeTrue("Bob controls the permanent that exiled it");
    }

    // CR 702.75a: "any player who has controlled the permanent", also one who had it only while the trigger waited.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlayerWhoHadTheLandOnlyWhileTheTriggerWaitedMayLook(bool leaves)
    {
        using var game = new TestGame(alice: Library(SixLands), carol: new TestSeat(), dave: new TestSeat());
        var chosen = (Card)LibraryOf(game.Alice)[0];
        game.Script(game.Alice).QueueFromRevealed(chosen);
        var bridge = game.Enter(game.Alice, Bridge);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            bridge.ChangeController(game.Bob);
            bridge.ChangeController(game.Carol);
            if (leaves) game.Leave(bridge, ZoneType.Graveyard);
            else
            {
                // A copy of the game made now resolves the trigger with its own players.
                var copy = GameStateCloner.Clone(game.Players);
                ((Permanent)copy.CardMap[bridge.InstanceId]).LiveState.PastControllers
                    .Should().Equal(copy.PlayerMap[game.Alice], copy.PlayerMap[game.Bob]);
            }

            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        chosen.FaceDownExileLookers.Should().BeEquivalentTo([game.Alice, game.Bob, game.Carol]);
        chosen.MayLookAtFaceDownExile(game.Players[3]).Should().BeFalse("Dave has never controlled it");
    }

    // CR 400.7: who controlled the old object says nothing about the new one.
    [Fact]
    public async Task AReturnedPermanentForgetsWhoControlledTheOldObject()
    {
        using var game = new TestGame(alice: Library(SixLands));
        var bridge = (Permanent)game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();
        bridge.ChangeController(game.Bob);
        game.Leave(bridge, ZoneType.Exile);
        game.Services.Zones.MoveCard(bridge, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();

        ((Card)bridge.ExiledBy(bridge.Ref).Single()).FaceDownExileLookers.Should().Equal(game.Alice);
    }

    // CR 707.2, 607.2a, 707.7: the copy hides its own card and returns that one alone.
    [Fact]
    public async Task ACloneOfTheWatcherHidesAndReturnsItsOwnCard()
    {
        using var game = new TestGame(alice: Library(SixLands), bob: Library(SixLands));
        var watcher = (Permanent)game.Enter(game.Bob, "Watcher for Tomorrow");
        await game.ResolveAsync();
        var bobs = watcher.ExiledBy(watcher.Ref).Single();
        game.Script(game.Alice).QueueChoice(_ => [watcher]);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        await game.ResolveAsync();
        var alices = (Card)Exiled(game.Alice).Single();
        alices.IsExiledFaceDown.Should().BeTrue();
        alices.MayLookAtFaceDownExile(game.Bob).Should().BeFalse();

        game.Leave(clone, ZoneType.Graveyard);
        await game.ResolveAsync();

        alices.Zone.Should().Be(ZoneType.Hand);
        bobs.Zone.Should().Be(ZoneType.Exile, "the original's link is its own");
        game.Leave(watcher, ZoneType.Hand);
        await game.ResolveAsync();
        bobs.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 800.4a: the owner of the land and the hidden card leaves; nothing is stranded and the game goes on.
    [Fact]
    public async Task AnOwnerWhoConcedesTakesTheHiddenCardAlong()
    {
        using var game = new TestGame(alice: Library(SixLands), carol: new TestSeat());
        var bridge = (Permanent)game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();
        var hidden = (Card)Exiled(game.Alice).Single();
        bridge.ChangeController(game.Bob);

        var conceded = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await conceded;

        game.Bob.Zones.Battlefield.GetCards().Should().NotContain(bridge);
        hidden.IsExiledFaceDown.Should().BeFalse();
        GameStateCloner.Clone(game.Players).PlayerMap.Should().ContainKey(game.Bob);
    }

    [Fact]
    public async Task ACardThatLeavesExileIsFaceUpAndLooksNoLonger()
    {
        using var game = new TestGame(alice: Library(SixLands));
        var chosen = (Card)LibraryOf(game.Alice)[0];
        game.Script(game.Alice).QueueFromRevealed(chosen);
        var bridge = game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();

        game.Services.Zones.MoveCard(chosen, ZoneType.Exile, ZoneType.Hand, game.Alice);
        bridge.ChangeController(game.Bob);

        chosen.IsExiledFaceDown.Should().BeFalse();
        chosen.FaceDownExileLookers.Should().BeEmpty();
        bridge.ExiledBy(bridge.Ref).Should().BeEmpty("a card that left exile is a new object, not the one exiled");
    }

    [Fact]
    public async Task AReturnedPermanentIsANewObjectThatHidesItsOwnCard()
    {
        using var game = new TestGame(alice: Library(SixLands));
        var cards = LibraryOf(game.Alice);
        game.Script(game.Alice).QueueFromRevealed(cards[0]);
        game.Script(game.Alice).QueueFromRevealed((revealed, _) => revealed[0]);
        var bridge = game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();
        var first = bridge.Ref;
        var secondTop = LibraryOf(game.Alice)[0];

        game.Leave(bridge, ZoneType.Exile);
        game.Services.Zones.MoveCard(bridge, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();

        bridge.Ref.Should().NotBe(first);
        Exiled(game.Alice).Should().HaveCount(2);
        bridge.ExiledBy(first).Should().ContainSingle().Which.Should().BeSameAs(cards[0]);
        bridge.ExiledBy(bridge.Ref).Should().ContainSingle().Which.Should().BeSameAs(secondTop,
            "the new object reads only the card it hid, never the old object's (CR 400.7)");
        ((Card)cards[0]).IsExiledFaceDown.Should().BeTrue();
        ((Card)secondTop).IsExiledFaceDown.Should().BeTrue();
    }

    [Fact]
    public async Task APermanentThatLeavesBeforeTheTriggerResolvesStillHidesTheCardForItsController()
    {
        using var game = new TestGame(alice: Library(SixLands));
        var chosen = (Card)LibraryOf(game.Alice)[0];
        game.Script(game.Alice).QueueFromRevealed(chosen);
        var bridge = game.Enter(game.Alice, Bridge);
        var onBattlefield = bridge.Ref;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(bridge, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        chosen.IsExiledFaceDown.Should().BeTrue("the trigger resolves without its source");
        chosen.MayLookAtFaceDownExile(game.Alice).Should().BeTrue();
        chosen.MayLookAtFaceDownExile(game.Bob).Should().BeFalse();
        bridge.ExiledBy(bridge.Ref).Should().BeEmpty("the card in the graveyard is a new object that exiled nothing");
        bridge.ExiledBy(onBattlefield).Should().ContainSingle().Which.Should().BeSameAs(chosen);
    }

    [Fact]
    public async Task EachInstanceOfTheKeywordHidesItsOwnCardInTheOrderPrinted()
    {
        using var game = new TestGame(alice: Library("Forest", "Island", "Swamp", "Mountain", "Plains", "Wastes", "Forest", "Island", "Swamp"));
        var cards = LibraryOf(game.Alice);
        var looks = new List<IReadOnlyList<ICard>>();
        game.Script(game.Alice).QueueFromRevealed((revealed, _) => { looks.Add(revealed); return revealed[1]; });
        game.Script(game.Alice).QueueFromRevealed((revealed, _) => { looks.Add(revealed); return revealed[0]; });

        var ursine = game.Enter(game.Alice, "Evercoat Ursine");
        await game.ResolveAsync();

        looks.Should().HaveCount(2, "two instances are two triggers (CR 702.75a, 603.3b)");
        looks[0].Should().Equal(cards.Take(3));
        looks[1].Should().Equal(cards.Skip(3).Take(3), "after the first look the second sees the next top three");
        Exiled(game.Alice).Should().HaveCount(2);
        ursine.ExiledBy(ursine.Ref).Should().HaveCount(2).And.OnlyContain(card => ((Card)card).IsExiledFaceDown);
        LibraryOf(game.Alice).Should().HaveCount(7);
    }

    [Fact]
    public async Task TwoLandsEnteringTogetherAskTheirControllersInApnapOrder()
    {
        using var game = new TestGame(alice: Library(SixLands), bob: Library(SixLands), carol: new TestSeat());
        var order = new List<string>();
        game.Script(game.Alice).QueueFromRevealed((revealed, _) => { order.Add("Alice"); return revealed[0]; });
        game.Script(game.Bob).QueueFromRevealed((revealed, _) => { order.Add("Bob"); return revealed[0]; });
        game.Script(game.Carol).QueueFromRevealed((revealed, _) => { order.Add("Carol"); return revealed[0]; });

        game.Enter(game.Bob, "Spinerock Knoll");
        game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();

        order.Should().Equal("Bob", "Alice");  // CR 603.3b: the active player's trigger goes on the stack first, so it resolves last
        Exiled(game.Alice).Should().ContainSingle();
        Exiled(game.Bob).Should().ContainSingle();
        Exiled(game.Carol).Should().BeEmpty();
        ((Card)Exiled(game.Alice).Single()).MayLookAtFaceDownExile(game.Bob).Should().BeFalse();
        ((Card)Exiled(game.Bob).Single()).MayLookAtFaceDownExile(game.Alice).Should().BeFalse();
    }

    [Fact]
    public async Task AReplacementThatSendsTheCardElsewhereLeavesItFaceUpAndUnlinked()
    {
        using var game = new TestGame(alice: Library(SixLands));
        var chosen = (Card)LibraryOf(game.Alice)[0];
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (intent, _) => ReferenceEquals(intent.Card, chosen) && intent.ToZone == ZoneType.Exile,
            (intent, _) => intent with { ToZone = ZoneType.Graveyard }));
        game.Script(game.Alice).QueueFromRevealed(chosen);

        var bridge = game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();

        chosen.Zone.Should().Be(ZoneType.Graveyard);
        chosen.IsExiledFaceDown.Should().BeFalse();
        bridge.ExiledBy(bridge.Ref).Should().BeEmpty();
        LibraryOf(game.Alice).Should().HaveCount(5, "the rest still go to the bottom");
    }

    [Fact]
    public async Task ACopyOfTheGameHasTheSameHiddenCardLookersAndLink()
    {
        using var game = new TestGame(alice: Library(SixLands), carol: new TestSeat());
        var chosen = LibraryOf(game.Alice)[1];
        ClonedGame? whilePending = null;
        game.Script(game.Alice).QueueFromRevealed((revealed, _) =>
        {
            whilePending = GameStateCloner.Clone(game.Players);
            return chosen;
        });
        var bridge = game.Enter(game.Alice, Bridge);
        await game.ResolveAsync();
        bridge.ChangeController(game.Bob);

        var pending = whilePending!;
        ((Card)pending.CardMap[chosen.InstanceId]).Zone.Should().Be(ZoneType.Library,
            "a copy made while the choice is pending is of the game before it");
        pending.PlayerMap[game.Alice].Zones.Library.Count.Should().Be(6);
        Exiled(game.Alice).Should().ContainSingle("what the copy does is not done in the game");

        var clone = GameStateCloner.Clone(game.Players);
        var hidden = (Card)clone.CardMap[chosen.InstanceId];
        hidden.IsExiledFaceDown.Should().BeTrue();
        hidden.FaceDownExileLookers.Should().BeEquivalentTo(
            [clone.PlayerMap[game.Alice], clone.PlayerMap[game.Bob]]);
        hidden.MayLookAtFaceDownExile(clone.PlayerMap[game.Carol]).Should().BeFalse();
        var copiedBridge = (Permanent)clone.CardMap[bridge.InstanceId];
        copiedBridge.ExiledBy(copiedBridge.Ref).Should().ContainSingle().Which.Should().BeSameAs(hidden);
        // CR 702.75a — control changing in the copy reaches the copy's card, not the game's.
        copiedBridge.ChangeController(clone.PlayerMap[game.Carol]);
        hidden.MayLookAtFaceDownExile(clone.PlayerMap[game.Carol]).Should().BeTrue();
        ((Card)chosen).MayLookAtFaceDownExile(game.Carol).Should().BeFalse();
    }
}
