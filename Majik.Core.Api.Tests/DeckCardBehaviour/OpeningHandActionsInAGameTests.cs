using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>Actions from the opening hand in real games (CR 103.6): the starting player takes theirs in any order, then
/// each other player in turn order; an accepted reveal is shown to everyone until the first turn begins (CR 103.6b) and a
/// declined card is told to nobody.</summary>
public sealed class OpeningHandActionsInAGameTests
{
    private const string Sanctity = "Leyline of Sanctity";
    private const string Devourer = "Devourer of Destiny";

    /// <summary>The starting seat is seat one, so turn order is Bob, (Carol, Dan,) Alice.</summary>
    private const int BobStarts = 1;

    private sealed record Asked(Guid Seat, string Kind, string? Card, IReadOnlyList<string> Cards);

    private static string Kind(PromptDto p) => p.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)) || p.ChoiceView?.Kind == "YesNo"
        ? "yesno" : p.ChoiceView?.Kind ?? string.Join(",", p.ExpectedKinds);

    private static IReadOnlyList<string> Offered(PromptDto p) =>
        (p.ChoiceOptions?.Select(o => o.Label) ?? (p.Candidates ?? []).Select(c => c.Name)).ToList();

    private static Asked Read(PromptDto p) => new(p.PlayerId, Kind(p), p.YesNoView?.SourceCardName, Offered(p));

    private static LiveTable Table(int seats, string[] bob, string[]? alice = null)
    {
        var t = seats == 2
            ? LiveTable.Create(new Seat(Hand: alice), new Seat(Hand: bob))
            : LiveTable.Create(new Seat(Hand: alice), new Seat(Hand: bob), new Seat(), new Seat());
        t.KeepOpeningHands = true;
        return t;
    }

    /// <summary>Puts the named cards first in an order question, in that order.</summary>
    private static void Order(LiveTable t, params string[] first) => t.ChoiceAnswer = p =>
    {
        if (p.ChoiceView?.Kind != "Order") return null;
        var options = p.ChoiceOptions?.Select(o => (o.Id, Name: o.Label)).ToList()
            ?? (p.Candidates ?? []).Select(c => (Id: c.InstanceId, c.Name)).ToList();
        return new ChoiceCommand("Order", options
            .OrderBy(o => Array.IndexOf(first, o.Name) is var i and >= 0 ? i : first.Length)
            .Select(o => o.Id).ToList());
    };

    /// <summary>Which of one seat's hand <paramref name="viewer"/> is shown, by name.</summary>
    private static List<string> HandSeen(GameFacade game, Player viewer, Player of) =>
        game.GetStateFor(viewer.Id)!.Players.Single(seat => seat.Id == of.Id).Hand.Cards
            .Select(card => card.Name).Where(name => name is Sanctity or Devourer).ToList();

    [Theory]
    [Validates(Sanctity, 1)]
    [Validates(Devourer, 1)]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task TheStartingPlayer_TakesTheirActionsInTheOrderTheyChoose_AndTheOthersSeeAnAcceptedReveal(
        int seats, bool revealFirst)
    {
        var t = Table(seats, [Sanctity, Devourer], alice: [Sanctity]);
        Order(t, revealFirst ? [Devourer, Sanctity] : [Sanctity, Devourer]);

        var asked = new List<Asked>();
        var shownToAliceAt = new List<(Asked Prompt, List<string> Seen)>();
        var events = new List<GameEvent>();
        t.Facade.EventBus.SubscribeAll(events.Add);
        t.Observe = p =>
        {
            var prompt = Read(p);
            if (prompt.Kind is not ("yesno" or "Order")) return;
            asked.Add(prompt);
            var seen = HandSeen(t.Facade, t.Alice, t.Bob);
            shownToAliceAt.Add((prompt, seen));
            foreach (var viewer in t.Facade.Seats.Where(seat => seat != t.Bob && seat != t.Alice))
                HandSeen(t.Facade, viewer, t.Bob).Should().Equal(seen);
        };
        List<string>? seenOnTurnOne = null;
        await t.RunAsync(
            _ => { seenOnTurnOne ??= HandSeen(t.Facade, t.Alice, t.Bob); return null; },
            _ => { seenOnTurnOne ??= HandSeen(t.Facade, t.Alice, t.Bob); return null; },
            firstPlayerSlot: BobStarts);

        t.Problems.Should().BeEmpty();
        asked.First().Should().Match<Asked>(a => a.Seat == t.Bob.Id && a.Kind == "Order",
            "the starting player orders their own actions first");
        asked.First().Cards.Should().BeEquivalentTo([Sanctity, Devourer]);
        var bobs = asked.Where(a => a.Seat == t.Bob.Id && a.Kind == "yesno").Select(a => a.Card).ToList();
        bobs.Should().Equal(revealFirst ? [Devourer, Sanctity] : [Sanctity, Devourer]);
        asked.FindLastIndex(a => a.Seat == t.Bob.Id).Should().BeLessThan(asked.FindIndex(a => a.Seat == t.Alice.Id),
            "the starting player is done before the next player takes theirs (CR 103.6)");

        var second = shownToAliceAt.Single(s => s.Prompt.Seat == t.Bob.Id && s.Prompt.Card == (revealFirst ? Sanctity : Devourer));
        second.Seen.Should().Equal(revealFirst ? [Devourer] : [], "an accepted reveal is shown to every player (CR 103.6b)");
        shownToAliceAt.Single(s => s.Prompt.Seat == t.Alice.Id && s.Prompt.Kind == "yesno").Seen
            .Should().Equal([Devourer], "it stays revealed while the next player takes theirs (CR 103.6b)");
        seenOnTurnOne.Should().BeEmpty("it is revealed only until the first turn begins (CR 103.6b)");
        events.OfType<CardRevealedEvent>().Where(e => e.Card.Name == Devourer).Should().ContainSingle()
            .Which.Viewers.Should().BeNull();
        t.Bob.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == Sanctity);
        t.Alice.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == Sanctity);
        t.Bob.Zones.Exile.Count.Should().Be(3, "one of the four looked at stays on top, at Bob's first upkeep");
    }

    [Theory]
    [Validates(Sanctity, 1)]
    [Validates(Devourer, 1)]
    [InlineData(2, Devourer)]
    [InlineData(2, Sanctity)]
    [InlineData(4, Devourer)]
    [InlineData(4, Sanctity)]
    public async Task ADeclinedCard_IsToldToNobody(int seats, string declined)
    {
        var t = Table(seats, [Sanctity, Devourer]);
        Order(t, Devourer, Sanctity);

        var events = new List<GameEvent>();
        t.Facade.EventBus.SubscribeAll(events.Add);
        var seenByOthers = new List<string>();
        var declinedWasAsked = false;
        t.Observe = p =>
        {
            foreach (var viewer in t.Facade.Seats.Where(seat => seat != t.Bob))
                seenByOthers.AddRange(HandSeen(t.Facade, viewer, t.Bob));
            declinedWasAsked |= p.YesNoView?.SourceCardName == declined;
            t.YesNoAnswer = p.YesNoView?.SourceCardName != declined;
        };
        // As the game stands when it first gives priority: a card not taken is still only in its owner's hand.
        List<GameEvent>? before = null;
        ICard? kept = null;
        GameCommand? Look(PromptDto p)
        {
            before ??= [.. events];
            kept ??= t.Bob.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == declined);
            return null;
        }
        await t.RunAsync(Look, Look, firstPlayerSlot: BobStarts);

        t.Problems.Should().BeEmpty();
        declinedWasAsked.Should().BeTrue("a card is declined by answering its own question");
        kept.Should().NotBeNull("a declined card stays in the hand");
        seenByOthers.Should().NotContain(declined);
        before!.OfType<CardRevealedEvent>().Should().NotContain(e => e.Card.Name == declined);
        foreach (var viewer in t.Facade.Seats.Where(seat => seat != t.Bob))
            before!.Select(e => EventPayloadBuilder.Build(e, viewer, null).GetRawText())
                .Should().NotContain(json => json.Contains(declined) || json.Contains(kept!.InstanceId.ToString()),
                    "no event tells another seat about a card that was not taken (CR 103.6)");
        var exiled = declined == Devourer ? 0 : 3;
        t.Bob.Zones.Exile.Count.Should().Be(exiled);
        t.Bob.Zones.Battlefield.GetCards().Count(c => c.Name == Sanctity).Should().Be(declined == Sanctity ? 0 : 1);
    }

    [Theory]
    [Validates(Sanctity, 1)]
    [Validates(Devourer, 1)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoCopiesOfEach_AreEachTakenByThemselves(int seats)
    {
        var t = Table(seats, [Sanctity, Devourer, Sanctity, Devourer]);
        Order(t, Devourer, Sanctity);
        var asked = new List<string?>();
        t.Observe = p => { if (Kind(p) == "yesno") asked.Add(p.YesNoView?.SourceCardName); };
        var events = new List<GameEvent>();
        t.Facade.EventBus.SubscribeAll(events.Add);

        await t.RunAsync(_ => null, _ => null, firstPlayerSlot: BobStarts);

        t.Problems.Should().BeEmpty();
        asked.Should().Equal(Devourer, Devourer, Sanctity, Sanctity);
        t.Bob.Zones.Battlefield.GetCards().Count(c => c.Name == Sanctity).Should().Be(2);
        events.OfType<CardRevealedEvent>().Where(e => e.Card.Name == Devourer)
            .Select(e => e.Card.InstanceId).Should().HaveCount(2).And.OnlyHaveUniqueItems();
        t.Bob.Zones.Exile.Count.Should().Be(6, "each reveal made its own first-upkeep trigger (CR 603.7b)");
    }

    [Theory]
    [Validates(Devourer, 1)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DevourerOfDestiny_KeepsTheChosenCardOnTop_OrNone_AndExilesTheRest(bool keep)
    {
        var t = LiveTable.Create(new Seat(Hand: [Devourer]), new Seat());
        List<Guid> looked = [];
        var library = 0;
        t.LibraryPickAnswer = p =>
        {
            looked = (p.Candidates ?? p.LibraryView)!.Select(card => card.InstanceId).ToList();
            library = t.Alice.Zones.Library.Count;
            return new ChooseLibraryPickCommand(keep ? looked[2] : null);
        };

        await t.RunAsync(_ => null);

        t.Problems.Should().BeEmpty();
        looked.Should().HaveCount(4);
        t.Alice.Zones.Exile.GetCards().Select(card => card.InstanceId)
            .Should().BeEquivalentTo(keep ? looked.Where(id => id != looked[2]) : looked);
        t.Alice.Zones.Library.Count.Should().Be(library - (keep ? 3 : 4));
        if (keep) t.Alice.Zones.Library.GetCards().First().InstanceId.Should().Be(looked[2]);
    }

    // No claim: the card is hand-written and stays refused until its instruction is read.
    [Fact]
    public async Task ChancellorOfTheTangle_AddsItsManaAtTheRevealersFirstMainPhaseOnly()
    {
        var t = LiveTable.Create(new Seat(), new Seat(Hand: ["Chancellor of the Tangle"]));
        var seen = new SortedDictionary<int, int>();
        var turn = 0;
        Guid? active = null;
        void Note()
        {
            if (active != t.Facade.ActivePlayerId) (active, turn) = (t.Facade.ActivePlayerId, turn + 1);
            if (t.Facade.CurrentPhase == StepStateType.PreCombatMain && t.StackCount == 0)
                seen[turn] = Math.Max(seen.GetValueOrDefault(turn), t.Bob.ManaPool.Green);
        }

        await t.RunAsync(_ => { Note(); return null; }, _ => { Note(); return null; }, maxTurns: 4);

        t.Problems.Should().BeEmpty();
        seen.Should().Equal(new SortedDictionary<int, int> { [1] = 0, [2] = 1, [3] = 0, [4] = 0 },
            "Bob's first main phase of the game is in turn two, and the ability triggers once (CR 603.7b)");
    }

    [Fact]
    [Validates(Devourer, 1)]
    public async Task ASaveBetweenTwoActions_ReplaysTheFirstAndLetsTheSecondBeAnsweredAnotherWay()
    {
        static LiveTable Position()
        {
            var table = Table(2, [Sanctity, Devourer]);
            Order(table, Devourer, Sanctity);
            return table;
        }

        var live = Position();
        GameSnapshot? between = null;
        live.Observe = p =>
        {
            if (p.YesNoView?.SourceCardName == Sanctity) between = live.Facade.SaveSnapshot();
        };
        await live.RunAsync(_ => null, _ => null, firstPlayerSlot: BobStarts);
        live.Problems.Should().BeEmpty();
        live.Bob.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == Sanctity);

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var restored = await GameFacade.FromSnapshot(
            JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(between.Should().NotBeNull().And.Subject))!,
            () => Position().Facade, game => game.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        using var timeout = new CancellationTokenSource(HangGuard.Bound);
        var open = await prompts.Reader.ReadAsync(timeout.Token);
        while (prompts.Reader.TryRead(out var later)) open = later;
        open.YesNoView!.SourceCardName.Should().Be(Sanctity, "the reveal was already answered");
        HandSeen(restored, restored.Alice, restored.Bob).Should().Equal(Devourer);

        await restored.SubmitAsync(new ChooseYesNoCommand(false) { PlayerId = open.PlayerId })
            .WaitAsync(HangGuard.Bound);
        restored.Bob.Zones.Battlefield.GetCards().Should().BeEmpty("the Leyline was declined in this line of play");
        restored.Bob.Zones.Hand.GetCards().Should().Contain(c => c.Name == Sanctity);
        live.Bob.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == Sanctity, "the live game is untouched");
    }
}
