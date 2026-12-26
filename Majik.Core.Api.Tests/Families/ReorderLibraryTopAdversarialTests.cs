using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("short libraries and copied spells with and without the shuffle and draw")]
public sealed class ReorderLibraryTopAdversarialTests
{
    private static readonly (string Name, int Count, bool Draws)[] Spells =
        [("Index", 5, false), ("Omen", 3, true), ("Ponder", 3, true)];

    public static TheoryData<string, bool, int, int> ShortLibraries()
    {
        var cases = new TheoryData<string, bool, int, int>();
        foreach (var (name, _, draws) in Spells)
        foreach (var seats in new[] { 2, 4 })
        foreach (var length in new[] { 0, 1, 2 })
            cases.Add(name, draws, seats, length);
        return cases;
    }

    [Theory]
    [MemberData(nameof(ShortLibraries))]
    public async Task ShortLibraries_DoAsMuchOfTheSpellAsTheyCan(string name, bool draws, int seats, int length)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library.Take(length).ToArray()),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        var looked = game.Record<CardRevealedEvent>();
        var shuffled = game.Record<LibraryShuffledEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        var ordered = you.Zones.Library.GetCards().ToArray();
        game.Script(you).QueueChoice(choices => { choices.Should().Equal(ordered.Cast<object>()); return choices; });
        if (draws) game.Script(you).QueueYesNo(true);
        await ScenarioKit.Cast(game, you, name, Mana(name));
        await game.ResolveAsync();

        decisions.Entries.Select(d => d.Decision).OfType<ChooseOrder<ICard>>().Should().HaveCount(length == 2 ? 1 : 0);
        decisions.Entries.Select(d => d.Decision).OfType<DeclarativeChoice>()
            .Where(d => d.Request.Description == "Shuffle your library?").Should().HaveCount(draws ? 1 : 0);
        shuffled.Should().HaveCount(draws ? 1 : 0).And.OnlyContain(e => e.Player == you);
        drawn.Should().HaveCount(length == 0 || !draws ? 0 : 1);
        you.HasLost.Should().Be(draws && length == 0);
        if (length != 1)
        {
            looked.Should().BeEmpty();
            return;
        }

        var look = looked.Should().ContainSingle().Which;
        look.Card.Should().BeSameAs(ordered[0]);
        look.Viewers.Should().NotBeNull().And.Equal(you);
        foreach (var viewer in game.Players.Skip(1))
            EventPayloadBuilder.Build(look, viewer, null).GetRawText().Should().ContainEquivalentOf("\"hidden\":true");
    }

    [Fact]
    public async Task KeepingTheOfferedOrderDrawsTheOriginalTop()
    {
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library));
        var player = game.Alice;
        var original = player.Zones.Library.GetCards().ToArray();
        game.Script(player).QueueYesNo(false);
        var drawn = game.Record<CardDrawnEvent>();

        await ScenarioKit.Cast(game, player, "Ponder", "U");
        await game.ResolveAsync();

        drawn.Should().ContainSingle().Which.Card.Should().BeSameAs(original[0]);
        player.Zones.Library.GetCards().Should().Equal(original.Skip(1));
    }

    [Fact]
    public async Task AnEmptyLibraryDrawCanWaitForItsReplacementExactlyOnce()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var replace = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>((draw, _) => draw.Player == game.Alice,
            (_, _) => throw new InvalidOperationException("the replacement must be awaited"),
            async (_, _, resolution) =>
            {
                attempts++;
                asked.TrySetResult();
                await replace.Task.WaitAsync(HangGuard.Bound, resolution.Ct);
                return null;
            }, oneShot: true));
        game.Script(game.Alice).QueueYesNo(false);
        await ScenarioKit.Cast(game, game.Alice, "Ponder", "U");
        var resolving = game.ResolveAsync();
        try
        {
            await asked.Task.WaitAsync(HangGuard.Bound);
            game.Alice.HasLost.Should().BeFalse();
            attempts.Should().Be(1);
        }
        finally
        {
            replace.TrySetResult();
        }
        await resolving.WaitAsync(HangGuard.Bound);
        game.Alice.HasLost.Should().BeFalse();
        attempts.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStaleOrderLeavesTheCurrentTopAlone(bool shuffle)
    {
        // The first random choice keeps the two-card library in its original order.
        var seed = Enumerable.Range(1, 10).First(n => new GameRandom(n).Next(2) == 1);
        string[] deck = shuffle ? [.. ScenarioKit.Library.Take(2)] : ScenarioKit.Library;
        using var game = new TestGame(new TestSeat(Deck: deck), carol: new(), dave: new(), seed: seed);
        var you = game.Alice;
        var first = (Card)you.Zones.Library.CardsView[0];
        var firstRef = first.Ref;
        ICard[]? afterChange = null;
        game.Script(you).QueueChoice(choices =>
        {
            if (shuffle)
                LibraryShuffle.ShuffleLibrary(you, "test");
            else
            {
                game.Services.Zones.MoveCard(first, ZoneType.Library, ZoneType.Exile, you);
                game.Services.Zones.MoveCard(first, ZoneType.Exile, ZoneType.Library, you);
                you.Zones.Library.RemoveCard(first).Should().BeTrue();
                you.Zones.Library.InsertCardAt(0, first);
            }

            first.Ref.Should().NotBe(firstRef);
            afterChange = you.Zones.Library.GetCards().ToArray();
            if (shuffle) afterChange.Should().Equal(choices.Cast<ICard>());
            return choices.Reverse().ToArray();
        });
        game.Script(you).QueueYesNo(false);
        var drawn = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, you, "Ponder", "U");
        await game.ResolveAsync();

        afterChange.Should().NotBeNull();
        drawn.Should().ContainSingle().Which.Card.Should().BeSameAs(afterChange![0]);
        you.Zones.Library.GetCards().Should().Equal(afterChange.Skip(1));
    }

    [Fact]
    public async Task ReorderedCardsBecomeNewObjectsAndARevealedTopShowsOnlyTheNewOne()
    {
        // CR 701.20d-e. Every card looked at took part in the reorder; the card below them did not.
        using var game = new TestGame(new TestSeat(Deck: ScenarioKit.Library), carol: new(), dave: new());
        var you = game.Alice;
        game.Place(you, "Courser of Kruphix");
        var before = you.Zones.Library.GetCards().Cast<Card>().ToArray();
        var refs = before.Select(card => card.Ref).ToArray();
        bool SeenByAll(Card card) => game.Players.All(viewer => SeatCardView.Of(viewer, card).MayKnowFace);
        SeenByAll(before[0]).Should().BeTrue("the library's top card is revealed");
        game.Script(you).QueueChoice(cards => cards.Reverse().ToArray());

        await ScenarioKit.Cast(game, you, "Index", "U");
        await game.ResolveAsync();

        var after = you.Zones.Library.GetCards().Cast<Card>().ToArray();
        after.Should().Equal(before.Take(5).Reverse().Concat(before.Skip(5)));
        before.Take(5).Select(card => card.Ref).Should().NotIntersectWith(refs.Take(5));
        before[5].Ref.Should().Be(refs[5]);
        after.Take(6).Select(SeenByAll).Should().Equal(true, false, false, false, false, false);
    }

    public static TheoryData<string, int, bool, int> Copies()
    {
        var cases = new TheoryData<string, int, bool, int>();
        foreach (var (name, count, draws) in Spells)
        foreach (var seats in new[] { 2, 4 })
            cases.Add(name, count, draws, seats);
        return cases;
    }

    [Theory]
    [MemberData(nameof(Copies))]
    public async Task ASpellCopyOrdersItsOwnLibraryFirst(string name, int count, bool draws, int seats)
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library),
            carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var drawn = game.Record<CardDrawnEvent>();
        var casts = game.Record<SpellCastEvent>();
        var alice = game.Alice.Zones.Library.GetCards().ToArray();
        var bob = game.Bob.Zones.Library.GetCards().ToArray();
        var aliceOrder = alice.Take(count).Reverse().ToArray();
        var bobOrder = bob.Take(count).Skip(1).Append(bob[0]).ToArray();
        game.Script(game.Alice).QueueChoice(cards =>
        {
            cards.Should().Equal(alice.Take(count).Cast<object>());
            return [.. aliceOrder];
        });
        game.Script(game.Bob).QueueChoice(cards =>
        {
            cards.Should().Equal(bob.Take(count).Cast<object>());
            return [.. bobOrder];
        });
        if (draws)
        {
            game.Script(game.Alice).QueueYesNo(false);
            game.Script(game.Bob).QueueYesNo(false);
        }

        await ScenarioKit.CastAndCopy(game, game.Alice, game.Bob, name, Mana(name));

        drawn.Select(e => (e.Player, e.Card)).Should().Equal(draws ? [(game.Bob, bobOrder[0]), (game.Alice, aliceOrder[0])] : []);
        game.Alice.Zones.Library.GetCards().Should().Equal(aliceOrder.Skip(draws ? 1 : 0).Concat(alice.Skip(count)));
        game.Bob.Zones.Library.GetCards().Should().Equal(bobOrder.Skip(draws ? 1 : 0).Concat(bob.Skip(count)));
        casts.Select(e => e.Spell.Card.Name).Should().Equal(name, ScenarioKit.SpellCopier);
    }

    private static string Mana(string name) => SpellLines.Mana(EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost);

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task TheBotKeepsAKnownUsefulTopAndShufflesWithoutOne(bool foundLand, bool shouldShuffle)
    {
        // A land below the looked-at window must not influence the decision.
        string[] deck = ["Lightning Bolt", "Shock", foundLand ? "Mountain" : "Grizzly Bears", "Island", "Forest"];
        using var game = new TestGame(new TestSeat(Deck: deck), carol: new(), dave: new());
        var player = game.Alice;
        var shuffled = game.Record<LibraryShuffledEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        var log = new DecisionLog();
        log.Attach(game.Game);
        await ScenarioKit.Cast(game, player, "Ponder", "U");
        game.SetAgent(player, new BotPlayerAgent(player, new BotConfig("Default")));
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        var order = log.Entries.Should().ContainSingle(e => e.Decision is ChooseOrder<ICard>).Which;
        order.Origin.Should().Be(AnswerOrigin.Decider);
        var shuffle = log.Entries.Should().ContainSingle(e => e.Decision is DeclarativeChoice).Which;
        shuffle.Origin.Should().Be(AnswerOrigin.Decider);
        shuffled.Should().HaveCount(shouldShuffle ? 1 : 0);
        drawn.Should().ContainSingle();
        if (foundLand) drawn[0].Card.Name.Should().Be("Mountain");
    }

}
