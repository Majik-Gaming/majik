using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"You may put a (kind of card) from your hand onto the battlefield", alone or after a draw or a life gain, as a
/// card prints it: each firing puts one card of the kind from your hand, tapped where the words say, and nothing else of any
/// seat moves (CR 109.5, 608.2c, 608.2d).</summary>
internal sealed partial class HandEntryEffectGame : TriggeredEffectGame
{
    // More than the firings of any line, so the number that enters is the number of firings.
    private const int Held = 6;

    private static readonly ConditionalWeakTable<TestGame, List<Card>> Holding = [];

    [GeneratedRegex(@"^(?:(?:you gain (?<gain>\d+) life and )?draw (?<draw>a) card, then )?you may put an? (?<noun>basic land|land|creature)"
        + @" card(?<bound> with mana value 3 or less)? from your hand onto the battlefield(?<tapped> tapped)?$")]
    private static partial Regex Puts();

    internal override string Id => "hand-entry";

    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "you may put a land card from your hand onto the battlefield tapped");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        Puts().Match(effect) is { Success: true } words
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, Draws = words.Groups["draw"].Success ? 1 : 0 }
            : null;

    private static string Kind(Match words) => words.Groups["bound"].Success ? "cheap creature" : words.Groups["noun"].Value;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var (match, _) = HandCards.Of(Kind(Puts().Match(words.OwnWords!)));
        var held = Holding.GetOrCreateValue(game);
        for (var i = 0; i < Held; i++)
        {
            var card = HandCards.Hold(game, you, match);
            held.Add(card);
            game.Script(you).QueueFromHand(card);
        }
    }

    // CR 208.2a, 613.4a: a size that counts your lands follows the land that entered.
    internal override bool ChangesUnnamed(Permanent permanent)
    {
        if (permanent is not Creature creature || EmbeddedCardRepository.Shared.GetByName(permanent.Name)?.OracleText is not { } text
            || !text.Contains("power and toughness are each equal to the number of lands you control", StringComparison.Ordinal))
            return false;
        var lands = permanent.Controller!.Zones.Battlefield.GetCards().Count(card => card.HasType(CardType.Land));
        Assert.Equal((lands, lands), (creature.GetEffectivePower(), creature.GetEffectiveToughness()));
        return true;
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        var printed = Puts().Match(words.OwnWords!);
        var (match, _) = HandCards.Of(Kind(printed));
        var tapped = printed.Groups["tapped"].Success;
        var draws = printed.Groups["draw"].Success ? firings : 0;
        var gain = printed.Groups["gain"].Success ? int.Parse(printed.Groups["gain"].Value) * firings : 0;
        // CR 614.12: an opponent's Thalia, Heretic Cathar has your creatures and nonbasic lands enter tapped.
        var slowed = printed.Groups["noun"].Value == "creature" && game.Players.Any(seat => !ReferenceEquals(seat, you)
            && seat.Zones.Battlefield.GetCards().Any(card => card.Name == "Thalia, Heretic Cathar"));
        var entered = Holding.GetOrCreateValue(game).Where(card => card.Zone == ZoneType.Battlefield).Cast<Permanent>().ToList();
        Assert.All(entered, card => Assert.Equal((you, tapped || slowed), (card.Controller, card.IsTapped)));

        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var moved = seat == mine ? firings : 0;
            var battlefield = was[seat].Battlefield.Concat(Enumerable.Repeat(match, moved)).Order();
            Assert.Equal(battlefield, now[seat].Battlefield.Order());
            Assert.Equal(was[seat].Hand.Count - moved + (seat == mine ? draws : 0), now[seat].Hand.Count);
            Assert.Equal(was[seat].Library - (seat == mine ? draws : 0), now[seat].Library);
            Assert.Equal((was[seat].Life + (seat == mine ? gain : 0), was[seat].Exile), (now[seat].Life, now[seat].Exile));
        }
    }
}
