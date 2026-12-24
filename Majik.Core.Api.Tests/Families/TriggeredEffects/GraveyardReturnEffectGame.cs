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

/// <summary>
/// "return target ... card from your graveyard to your hand" or "to the battlefield", and "put target ... on top of your
/// library", as a card prints them (CR 400.7, 603.3d, 608.2b). Every seat has a graveyard of unlike cards; what each
/// choice offers is exactly the cards of your graveyard the words name, read here apart from the engine's reader, and
/// never the source after "another".
/// </summary>
internal sealed partial class GraveyardReturnEffectGame : TriggeredEffectGame
{
    // The cards the words are read on. The first of a kind is what is chosen: it changes nothing but the zone it is in.
    private static readonly string[] Stock =
    [
        "Grizzly Bears", "Hill Giant", "Ornithopter", "Mind Stone", "Phyrexian Arena", "Glorious Anthem", "Forest", "Island",
        "Lava Spike", "Divination", "Opt", "Lightning Bolt", "Kodama's Reach", "Walking Corpse", "Llanowar Elves", "Serra Angel",
        "White Knight", "Goblin Guide", "Vampire Nighthawk", "Selfless Spirit", "Cateran Brute", "Tombstone, Career Criminal",
    ];

    private static readonly ConditionalWeakTable<TestGame, List<Card>> Choices = [];

    private static readonly ConditionalWeakTable<TestGame, Words> Asked = [];

    [GeneratedRegex(@"^(?<may>you may )?(?:return|put) (?<subject>(?:another |up to (?:one|two) )?target .*?cards?(?: with mana value \d+ or less)?) from your graveyard (?<to>to your hand|to the battlefield(?: tapped)?|on top of your library)$")]
    private static partial Regex Returns();

    internal override string Id => "graveyard-return";

    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "return target artifact card from your graveyard to your hand");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        Returns().Match(effect) is { Success: true } words
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, Optional = words.Groups["may"].Success, OwnWords = effect }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        // Yours several times over: a line watching many departures takes a card for each.
        foreach (var player in game.Players)
            for (var copy = player == you ? 0 : 23; copy < 24; copy++)
                foreach (var name in Stock)
                    game.Place(player, name, ZoneType.Graveyard);
        var match = Returns().Match(words.OwnWords!);
        var subject = match.Groups["subject"].Value;
        var picks = subject.StartsWith("up to two ", StringComparison.Ordinal) ? 2 : 1;
        var to = match.Groups["to"].Value;
        Asked.GetOrCreateValue(game).Value = (to == "to your hand" ? ZoneType.Hand
            : to == "on top of your library" ? ZoneType.Library : ZoneType.Battlefield, picks);
        var chosen = Choices.GetOrCreateValue(game);
        game.Script(you).OtherTargets = request =>
        {
            var expected = GraveyardReturnSpellGame.Named(you, subject)
                .Where(card => !subject.StartsWith("another ", StringComparison.Ordinal) || !ReferenceEquals(card, source()))
                .Where(card => !chosen.Contains(card)).ToList();
            // "target creature card" may be the source's own card (CR 400.7e). The reading above knows no fixture's mana value.
            if (!subject.StartsWith("another ", StringComparison.Ordinal) && source() is Card { Zone: ZoneType.Graveyard } own
                && ReferenceEquals(own.Owner, you) && !expected.Contains(own) && subject.Contains("creature card", StringComparison.Ordinal)
                && EmbeddedCardRepository.Shared.GetByName(own.Name) is null)
                expected.Add(own);
            Assert.NotEmpty(expected);
            Assert.True(expected.ToHashSet().SetEquals(request.LegalCandidates.Cast<Card>()), $"offered [{string.Join(", ", request.LegalCandidates.Cast<Card>().Select(c => c.Name + (ReferenceEquals(c, source()) ? "*" : "")))}] for [{string.Join(", ", expected.Select(c => c.Name + (ReferenceEquals(c, source()) ? "*" : "")))}]");
            var taken = expected.Take(picks).ToArray();
            chosen.AddRange(taken);
            return [.. taken];
        };
    }

    // What moved is read from the seats, so a firing is judged alone; which cards they were is read from the choices.
    internal override void Check(TestGame game, Player you, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        var (to, picks) = Asked.GetOrCreateValue(game).Value;
        var chosen = Choices.GetOrCreateValue(game);
        var moved = firings * picks;
        Assert.True(chosen.Count(card => card.Zone != ZoneType.Graveyard) >= moved, $"{firings} firings chose {chosen.Count} cards");
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var here = seat == mine ? moved : 0;
            // No count of the graveyard: an Aura can join it while the ability resolves (CR 704.5m), and a token that
            // died leaves it by itself (CR 704.5d). The chosen cards are read above.
            Assert.Equal(was[seat].Hand.Count + (to == ZoneType.Hand ? here : 0), now[seat].Hand.Count);
            Assert.Equal(was[seat].Library + (to == ZoneType.Library ? here : 0), now[seat].Library);
            // An Aura whose creature died leaves as the ability resolves, so only a return to it is counted there.
            if (to == ZoneType.Battlefield) Assert.Equal(was[seat].Battlefield.Count + here, now[seat].Battlefield.Count);
            Assert.Equal(was[seat].Life, now[seat].Life);
        }
    }

    private sealed class Words
    {
        public (ZoneType To, int Picks) Value { get; set; }
    }
}
