using FluentAssertions;
using Majik.Bot.Diagnostics;
using Majik.Bot.Evaluation;
using Majik.Bot.Heuristic;
using Majik.Bot.Search;
using Majik.Bot.Strategies;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// #6030 — CR 401.2, 402.3, 406.3, 708.2. Two games that differ only in cards
/// the bot may not look at give it the same scores, choices and diagnostics;
/// a card it may see still counts.
/// </summary>
public sealed class BotSeesOnlyWhatItsSeatSeesTests
{
    private static readonly ArchetypeWeights Weights = ArchetypeWeights.Default with { HiddenReach = 1.0 };

    private sealed class Sink : IBotDecisionSink
    {
        public List<BotDecision> Decisions { get; } = [];
        public void Record(BotDecision decision) => Decisions.Add(decision);
    }

    private static string Describe(PriorityAction action) => action switch
    {
        PriorityAction.CastSpell cast => $"cast {cast.Card.Name}",
        PriorityAction.PlayLand play => $"play {((ICard)play.Land).Name}",
        PriorityAction.ActivateAbility activate => $"activate {((ICard)activate.Ability.Source).Name}",
        _ => action.GetType().Name,
    };

    private static void FaceDownExile(TestGame game, ICard card, params Player[] lookers) =>
        game.Services.Zones.ExileFaceDown(card, ZoneType.Library, lookers, card.Owner!);

    private static ICard FromLibrary(Player player, string name) =>
        player.Zones.Library.GetCards().First(c => c.Name == name);

    // ── The opponent's hand ─────────────────────────────────────────────

    private static (double Score, string Choice, string Diagnostics, double Reach) WithHiddenCard(string hidden)
    {
        using var game = new TestGame(alice: new(Life: 1));
        game.Place(game.Bob, hidden, ZoneType.Hand);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var sink = new Sink();
        var ctx = game.Context(game.Alice);

        var choice = new PriorityPolicy(Weights, sink).Pick(ctx, game.Alice);

        return (BoardEval.Score(ctx, game.Alice, Weights), Describe(choice),
            string.Join(" | ", sink.Decisions.Select(d => $"{d.DecisionType} {d.Chosen} {d.ChosenScore} "
                + string.Join(",", d.Alternatives.Select(a => $"{a.Name}:{a.Score}")))),
            BoardEval.HiddenReachPenalty(game.Alice, game.Bob));
    }

    [Fact]
    public void SwappingAHiddenBoltForAForest_ChangesNothingTheBotComputes()
    {
        var bolt = WithHiddenCard("Lightning Bolt");
        var forest = WithHiddenCard("Forest");

        bolt.Reach.Should().Be(0);
        bolt.Should().Be(forest);
        bolt.Diagnostics.Should().NotBeEmpty("the policy scored something");
    }

    [Fact]
    public void ACardShownToOneSeat_CountsForThatSeatOnly_WhileItIsShown()
    {
        using var game = new TestGame(alice: new(Life: 1), carol: new(Life: 1));
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);

        using (HandReveals.ShowTo(game.Carol, [bolt]))
        {
            BoardEval.HiddenReachPenalty(game.Carol, game.Bob).Should().Be(3);
            BoardEval.HiddenReachPenalty(game.Alice, game.Bob).Should().Be(0);
        }
        BoardEval.HiddenReachPenalty(game.Carol, game.Bob).Should().Be(0, "the look is over");

        using (HandReveals.RevealToAll([bolt]))
        {
            BoardEval.HiddenReachPenalty(game.Alice, game.Bob).Should().Be(3);
            game.Services.Zones.MoveCard(bolt, ZoneType.Hand, ZoneType.Graveyard);
            game.Services.Zones.MoveCard(bolt, ZoneType.Graveyard, ZoneType.Hand);
            BoardEval.HiddenReachPenalty(game.Alice, game.Bob).Should().Be(0, "a new object was never shown");
        }
    }

    [Fact]
    public void ASampledWorld_StillCountsTheBurnItDealtTheOpponent()
    {
        using var game = new TestGame(alice: new(Life: 1));
        game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        var ctx = game.Context(game.Alice);

        BoardEval.SampledReachPenalty(game.Alice, game.Bob).Should().Be(3);
        BoardEval.ScoreSampled(ctx, game.Alice, Weights)
            .Should().Be(BoardEval.Score(ctx, game.Alice, Weights) - 3);

        var live = SimState.Capture(game.Players, game.Alice, 1, PhaseStateType.PreCombatMain, game.Alice);
        live.HasSampledHands.Should().BeFalse("its sandbox holds the real hands");
        live.WithDeterminization(["Forest"], worldSeed: 1).HasSampledHands.Should().BeTrue();
    }

    // ── The library, and what is not in it ──────────────────────────────

    // Two games: the deck and every count the same, one unseen card in exile
    // and the other in the library.
    private static (double Delta, string Action) Fetch(string exiledFaceDown, params string[] lookers)
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Grizzly Bears"]));
        FaceDownExile(game, FromLibrary(game.Alice, exiledFaceDown),
            lookers.Contains("Alice") ? [game.Alice] : []);
        var heath = (Land)game.Place(game.Alice, "Windswept Heath");
        var fetch = heath.Abilities.OfType<IActivatedAbility>().Single();

        var ctx = game.Context(game.Alice);
        var delta = ActivatedAbilityPolicy.ProjectActivateDelta(fetch, ctx, game.Alice, ArchetypeWeights.Default);
        return (delta, Describe(new PriorityPolicy(ArchetypeWeights.Default).Pick(ctx, game.Alice)));
    }

    [Fact]
    public void AFetch_IsValuedAlike_WhetherItsTargetWasExiledUnseenOrNot()
    {
        var result = Fetch("Forest");
        result.Should().Be(Fetch("Grizzly Bears"));
        result.Delta.Should().BePositive();
        result.Action.Should().Be("activate Windswept Heath");
    }

    [Fact]
    public void AFetch_IsHeld_WhenTheBotMayLookAtItsOnlyTargetInExile()
    {
        Fetch("Forest", "Alice").Delta.Should().BeNegative();
    }

    [Fact]
    public void AFetch_IsHeld_WhenEveryTargetOfTheDeckIsInPlainSight()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Grizzly Bears"]));
        game.Services.Zones.MoveCard(FromLibrary(game.Alice, "Forest"), ZoneType.Library, ZoneType.Graveyard);

        SeatLibrary.MayHoldLand(game.Alice, [CardSubtype.Forest, CardSubtype.Plains]).Should().BeFalse();
    }

    [Fact]
    public void APlayerDealtNoDeck_MayAlwaysFindALand_AndIsSureOfNoCard()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);

        SeatLibrary.MayHoldLand(game.Alice, [CardSubtype.Forest]).Should().BeTrue();
        SeatLibrary.SurelyNonland(game.Alice).Should().Be(0);
        SeatLibrary.LikelyNonlandManaValues(game.Alice).Should().BeEmpty();
    }

    [Fact]
    public void AWishedLand_CanBeShuffledIn_EvenWithAnUnseenCardInExile()
    {
        using var game = new TestGame(alice: new(Deck: ["Grizzly Bears"], Sideboard: ["Forest"]));
        var alice = game.Alice;
        var land = alice.Zones.Sideboard.CardsView.Single();
        SeatLibrary.MayHoldLand(alice, []).Should().BeFalse();
        game.Services.Zones.MoveCard(land, ZoneType.Sideboard, ZoneType.Hand);
        SeatLibrary.MayHoldLand(alice, []).Should().BeFalse();
        FaceDownExile(game, FromLibrary(alice, "Grizzly Bears"));
        game.Services.Zones.MoveCard(land, ZoneType.Hand, ZoneType.Library);
        SeatLibrary.MayHoldLand(alice, [CardSubtype.Forest]).Should().BeTrue();
        SeatLibrary.SurelyNonland(alice).Should().Be(0);
    }

    [Fact]
    public void ManaValues_DoNotDiscloseTheOrderOfAnUnshuffledDeck()
    {
        using var game = new TestGame(alice: new(Deck: ["Grizzly Bears", "Elvish Mystic"]),
            bob: new(Deck: ["Elvish Mystic", "Grizzly Bears"]));
        SeatLibrary.LikelyNonlandManaValues(game.Alice).Should()
            .Equal(SeatLibrary.LikelyNonlandManaValues(game.Bob));
    }

    private static string Belch(string exiledFaceDown, int opponentLife)
    {
        string[] deck = [.. Enumerable.Repeat("Preordain", 12), "Island"];
        using var game = new TestGame(alice: new(Deck: deck), bob: new(Life: opponentLife));
        FaceDownExile(game, FromLibrary(game.Alice, exiledFaceDown));
        game.Place(game.Alice, "Goblin Charbelcher");
        game.AddMana(game.Alice, "{R}{R}{R}");

        var action = new BelcherComboSolver().TryGetNextWinningAction(game.Context(game.Alice), game.Alice);
        return action is null ? "none" : Describe(action);
    }

    [Theory]
    [InlineData(11, "activate Goblin Charbelcher")]
    [InlineData(12, "none")]
    public void TheBelcher_FiresAlike_WhereverTheUnseenLandIs(int opponentLife, string expected)
    {
        Belch("Island", opponentLife).Should().Be(expected);
        Belch("Preordain", opponentLife).Should().Be(expected);
    }

    [Fact]
    public void ALandInPlainSight_IsOneFewerToFear()
    {
        string[] deck = [.. Enumerable.Repeat("Preordain", 12), "Island"];
        using var game = new TestGame(alice: new(Deck: deck));
        SeatLibrary.SurelyNonland(game.Alice).Should().Be(12);

        game.Services.Zones.MoveCard(FromLibrary(game.Alice, "Island"), ZoneType.Library, ZoneType.Graveyard);

        SeatLibrary.SurelyNonland(game.Alice).Should().Be(12);
        game.Services.Zones.MoveCard(FromLibrary(game.Alice, "Preordain"), ZoneType.Library, ZoneType.Graveyard);
        SeatLibrary.SurelyNonland(game.Alice).Should().Be(11);
    }

    // A sampled world's opponent is simulated from the bot's guess at their
    // list: the one they were really dealt is not the bot's to know.
    [Theory]
    [InlineData("Grizzly Bears", "Forest", true, 0)]
    [InlineData("Forest", "Grizzly Bears", false, 10)]
    public void TheSimulatedOpponent_WorksFromTheGuessedList_NotTheOneReallyDealt(
        string dealt, string guessed, bool mayHoldLand, int surelyNonland)
    {
        using var game = new TestGame(bob: new(Deck: [.. Enumerable.Repeat(dealt, 10)]));

        DeterminizationSampler.Resample(
            [game.Alice, game.Bob], game.Alice.Id, [.. Enumerable.Repeat(guessed, 10)], worldSeed: 1);

        SeatLibrary.MayHoldLand(game.Bob, []).Should().Be(mayHoldLand);
        SeatLibrary.SurelyNonland(game.Bob).Should().Be(surelyNonland);
    }

    [Theory]
    [InlineData("Elvish Mystic", "Forest")]
    [InlineData("Grizzly Bears", "Siege Rhino")]
    [InlineData("Elvish Mystic", "Siege Rhino")]
    [InlineData("Grizzly Bears", "Forest")]
    public void Chalice_IgnoresBothAnUnknownLibrarySlotAndAFaceDownSpell(string exiled, string spellName)
    {
        using var game = new TestGame(alice: new(Deck: ["Grizzly Bears", "Elvish Mystic"]));
        FaceDownExile(game, FromLibrary(game.Alice, exiled));
        var card = (Permanent)game.Place(game.Bob, spellName, ZoneType.Hand);
        game.PushSpell(game.Bob, card);
        card.MarkFaceDown();
        var ctx = game.Context(game.Alice);
        ManaValueLockX.OpponentHasShown(ctx, game.Alice, 4).Should().BeFalse();
        ManaValueLockX.OpponentHasShown(ctx, game.Alice, 0).Should().BeFalse();
        ManaValueLockX.Choose(ctx, game.Alice, 4, _ => true).Should().Be(1);
    }

    private static int ChaliceX(string ownExiled, string opponentCard, bool opponentFaceDown)
    {
        using var game = new TestGame(alice: new(Deck: ["Grizzly Bears", "Grizzly Bears", "Elvish Mystic"]));
        FaceDownExile(game, FromLibrary(game.Alice, ownExiled));
        var theirs = (Permanent)game.Place(game.Bob, opponentCard);
        if (opponentFaceDown) theirs.MarkFaceDown();
        var exiled = game.Place(game.Bob, opponentCard, ZoneType.Library);
        if (opponentFaceDown) FaceDownExile(game, exiled);
        else game.Services.Zones.MoveCard(exiled, ZoneType.Library, ZoneType.Exile);

        return ManaValueLockX.Choose(game.Context(game.Alice), game.Alice, largestAffordable: 4, _ => true);
    }

    [Fact]
    public void AManaValueLock_ReadsNothingFromCardsItMayNotSee()
    {
        var x = ChaliceX("Grizzly Bears", "Elvish Mystic", opponentFaceDown: true);

        ChaliceX("Elvish Mystic", "Elvish Mystic", opponentFaceDown: true).Should().Be(x);
        ChaliceX("Grizzly Bears", "Siege Rhino", opponentFaceDown: true).Should().Be(x);
        ChaliceX("Grizzly Bears", "Siege Rhino", opponentFaceDown: false).Should().Be(4, "a card shown face up counts");
    }
}
