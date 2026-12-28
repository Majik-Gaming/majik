using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A card of the printed kind goes from the controller's hand onto the battlefield, one for each trigger; a card of
/// another kind and every other seat's hand stay (CR 109.5, 608.2d). Declined, nothing moves.</summary>
internal sealed class HandEntryInstructionGame : TriggerInstructionGame
{
    private readonly Dictionary<TestGame, (Card[] Matching, Card[] Others)> _held = [];

    internal override string Id => "hand-entry";

    internal override IReadOnlyList<string> Words =>
    [
        "you may put a land card from your hand onto the battlefield",
        "you may put a basic land card from your hand onto the battlefield tapped",
        "you may put an artifact card from your hand onto the battlefield",
        // A noncreature fixture cannot retrigger a watched creature entry.
        "you may put an artifact card from your hand onto the battlefield. That artifact gains haste",
        "you may put an artifact card from your hand onto the battlefield. That artifact gains haste. At the beginning of the next end step, put it on the bottom of your library. When you do, draw a card",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var (noun, _) = HandCards.Read(EntryWords(words));
        var (match, miss) = HandCards.Of(noun);
        // More than the events of any head make, so the number that enters is the number of triggers.
        _held[game] = (
            [.. Enumerable.Range(0, 3).Select(_ => HandCards.Hold(game, you, match))],
            [HandCards.Hold(game, you, miss), .. Opponents(game, you).Select(seat => HandCards.Hold(game, seat, match))]);
    }

    private static string EntryWords(string words) =>
        words.IndexOf(". ", StringComparison.Ordinal) is var split && split >= 0 ? words[..split] : words;

    internal override void Decline(TestGame game, Player you)
    {
        for (var i = 0; i < 16; i++) game.Script(you).QueueFromHand((Majik.Core.Cards.ICard?)null);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var (_, tapped) = HandCards.Read(EntryWords(words));
        var haste = words.Contains(" gains haste", StringComparison.Ordinal);
        var (matching, others) = _held[game];
        var before = matching.Count(card => card.Zone == ZoneType.Battlefield);
        return times =>
        {
            var entered = matching.Where(card => card.Zone == ZoneType.Battlefield).ToArray();
            Assert.Equal(before + times, entered.Length);
            Assert.All(entered.Cast<Permanent>(), card =>
            {
                Assert.Equal(tapped, card.IsTapped);
                Assert.Equal(haste, card.HasEffectiveKeyword("Haste"));
            });
            Assert.All(matching.Except(entered), card => Assert.Equal(ZoneType.Hand, card.Zone));
            Assert.All(others, card => Assert.Equal(ZoneType.Hand, card.Zone));
        };
    }
}
