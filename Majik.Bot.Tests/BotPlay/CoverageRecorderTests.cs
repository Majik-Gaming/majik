using System.Text;
using FluentAssertions;
using Majik.Bot.Tests.FullGameGate;
using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.BotPlay;

[Collection(HandlerHookCollection.Name)]
public sealed class CoverageRecorderTests(BotPlayPoolFixture cycle) : IClassFixture<BotPlayPoolFixture>
{
    /// <summary>Every event of a game with the ids it names: an id taken or an answer changed by a
    /// recorder shows here.</summary>
    private static async Task<(string Trace, GateGameResult Result)> Play(BotPlayGame game, bool record)
    {
        var trace = new StringBuilder();
        var result = await BotPlayRunner.PlayAsync(game, BotPlayRunner.ShortGameTurns, record, facade => facade.EventBus.SubscribeAll(e =>
            trace.AppendLine(e switch
            {
                CardMovedEvent m => $"moved {m.Card.InstanceId} {m.Card.Name} {m.FromZone} {m.ToZone}",
                SpellCastEvent c => $"cast {c.Spell.Id} {c.Spell.Card.InstanceId}",
                AbilityActivatedEvent a => $"activated {a.Ability.Id}",
                TurnStartedEvent t => $"turn {t.TurnNumber}",
                _ => e.GetType().Name,
            })));
        return (trace.ToString(), result);
    }

    /// <summary>Some games of a cycle, two of them at four seats.</summary>
    private IEnumerable<BotPlayGame> Sample()
    {
        var games = BotPlayRunner.Schedule(cycle.Decks, 7, 1);
        // Each release reshuffles the pool. Sample enough short duels to see
        // a nonmana activation even when the first few games only offer one.
        return games.Where(g => g.Decks.Count == 4).Take(2).Concat(games.Where(g => g.Decks.Count == 2).Take(8));
    }

    /// <summary>A card that changes zones is one card (CR 400.7 makes a new object, not a new card), and a
    /// token or a copy (CR 707) is none of the deck's.</summary>
    [Fact]
    public void ACardInManyZonesCountsOnce_AndACardNoDeckListsNotAtAll()
    {
        var game = BotPlayRunner.Schedule(cycle.Decks, 7, 1).First(g => g.Decks.Count == 2);
        var cards = EmbeddedCardRepository.Shared;
        var facade = GameFacade.Create(new GameSetup(
            game.Decks.Select((d, i) => SeatSetup.FromDeckList($"{d.Name}-{i}", d.List, cards)).ToArray(),
            cards, new GameOptions { Format = game.Format }));
        var recorder = new CoverageRecorder(game);
        recorder.Attach(facade);
        var player = facade.Seats[0];
        var card = player.Zones.Library.GetCards().First();
        var token = DeckCardShellBuilder.Build(cards.GetByName("Serra Angel")!);

        facade.EventBus.Publish(new CardDrawnEvent(card, player, 1));
        facade.EventBus.Publish(new CardMovedEvent(card, ZoneType.Hand, ZoneType.Exile));
        facade.EventBus.Publish(new CardMovedEvent(card, ZoneType.Exile, ZoneType.Hand));
        facade.EventBus.Publish(new CardDrawnEvent(token, player, 1));
        facade.EventBus.Publish(new CardMovedEvent(token, ZoneType.Hand, ZoneType.Battlefield));
        var table = new Dictionary<string, CardCoverage>(StringComparer.Ordinal);
        recorder.AddTo(table);

        table.Keys.Should().BeEquivalentTo(game.Decks.SelectMany(d => d.List).Select(e => e.Name).Distinct());
        table.Values.Sum(c => c.Hand).Should().Be(1);
        table.Values.Sum(c => c.Played).Should().Be(0);
    }

    [Fact]
    public void ACardNeverCast_IsOnTheListOfTheFurthestPointItReached()
    {
        CardCoverage Reached(int hand = 0, int offered = 0, int weighed = 0, int played = 0) =>
            new() { Games = 1, Hand = hand, Offered = offered, Weighed = weighed, Played = played };
        var report = CoverageReport.Of(new Dictionary<string, CardCoverage>
        {
            ["Grizzly Bears"] = Reached(),
            ["Serra Angel"] = Reached(hand: 1),
            ["Lightning Bolt"] = Reached(hand: 1, offered: 1),
            ["Giant Growth"] = Reached(hand: 1, offered: 1, weighed: 1),
            ["Island"] = Reached(hand: 1, offered: 1, weighed: 1, played: 1),
        }, EmbeddedCardRepository.Shared);

        report.NeverDrawn.Select(c => c.Card).Should().Equal("Grizzly Bears");
        report.DrawnNeverOffered.Select(c => (c.Card, c.Type)).Should().Equal(("Serra Angel", "Creature"));
        report.OfferedNeverTaken.Select(c => (c.Card, c.Reason)).Should().Equal(
            ("Giant Growth", "weighed, never chosen"),
            ("Lightning Bolt", "the bot's own rules dropped every offer"));
        (report.Cards, report.Played).Should().Be((5, 1));
    }

    [Fact]
    public void ALaterRound_DealsEveryCardItIsFor()
    {
        // A card refused at four seats is dealt only as a filler of a two-seat deck: no round for it alone holds it.
        // Nor does a round set out to hold a basic land: it is there as a filler, where a deck needs it.
        var refused = cycle.Decks.Refused.Select(r => r[..r.IndexOf(": refused at", StringComparison.Ordinal)]).ToHashSet(StringComparer.Ordinal);
        var wanted = cycle.Decks.Dealt.Where(c => !refused.Contains(c) && !DeckGenerator.IsFillerBasic(c)).Order(StringComparer.Ordinal)
            .Where((_, i) => i % 200 == 0).ToHashSet(StringComparer.Ordinal);
        var later = DeckGenerator.Generate(cycle.Pool, EmbeddedCardRepository.Shared, 11, wanted: wanted);

        // A filler drawn from the whole pool may be one only a four-seat deck refuses; that is no card the round is for.
        later.Missing.Where(m => m.IndexOf(": refused at ", StringComparison.Ordinal) is var at
            && (at < 0 || wanted.Contains(m[..at]))).Should().BeEmpty();
        later.Dealt.Should().Contain(wanted);
        later.All.Count().Should().BeLessThan(cycle.Decks.All.Count() / 3);
    }

    [Fact]
    [ExpectsContainedFault]
    public async Task TheSameSeed_GivesTheSameGame_WithAndWithoutTheRecorder()
    {
        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        var table = new Dictionary<string, CardCoverage>(StringComparer.Ordinal);
        foreach (var game in Sample())
        {
            var plain = await Play(game, record: false);
            var recorded = await Play(game, record: true);

            recorded.Trace.Should().Be(plain.Trace, "the recorder must not change {0}", game);
            (recorded.Result.Turns, recorded.Result.Winner).Should().Be((plain.Result.Turns, plain.Result.Winner));
            recorded.Result.Signatures.Should().BeEquivalentTo(plain.Result.Signatures);
            plain.Result.Coverage.Should().BeNull();
            recorded.Result.Coverage!.AddTo(table);
        }

        // It did record: cards reached hands, were offered, cast, and abilities used.
        table.Values.Should().Contain(c => c.Hand > 0).And.Contain(c => c.Offered > 0).And.Contain(c => c.Played > 0);
        table.Values.SelectMany(c => c.Abilities).Should().Contain(a => a.Offered > 0).And.Contain(a => a.Used > 0);
        // A card held at a main phase reached a hand, also one dealt in an opening hand, which no
        // event announces.
        table.Values.Should().OnlyContain(c => c.HeldAtOwnMain <= c.Hand);
        // Whatever the bot cast or played was offered or reached without an offer (a cascade), and
        // every card cast from a hand was seen there.
        table.Values.Should().OnlyContain(c => c.Played <= c.Games && c.Offered <= c.Games);
    }
}
