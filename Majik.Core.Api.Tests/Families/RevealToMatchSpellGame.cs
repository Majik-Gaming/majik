using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RevealToMatchSpellGame : BoardSpellGame
{
    internal const string RowId = "reveal-to-match";
    internal const string HuntWords = "reveal cards from the top of your library until you reveal a nonland card, "
        + "then put all cards revealed this way into your hand";
    internal const string HarvestWords = "choose land or nonland. Reveal cards from the top of your library until you reveal "
        + "a card of the chosen kind. Put that card into your hand and the rest on the bottom of your library in a random order";

    internal override string Row => RowId;
    internal override string Words => HuntWords;
    internal override IEnumerable<string> OtherWords =>
    [
        HuntWords.Replace("reveal a nonland card", "exile a nonland card", StringComparison.Ordinal),
        HuntWords.Replace("all cards revealed this way", "that card", StringComparison.Ordinal),
        HarvestWords.Replace("random order", "any order", StringComparison.Ordinal),
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var harvest = words == HarvestWords;
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var expected = casters.Select(caster =>
        {
            var library = caster.Zones.Library;
            var start = harvest ? new[] { "Hill Giant", "Grizzly Bears", "Forest" }
                : new[] { "Plains", "Mountain", "Hill Giant" };
            for (var i = 0; i < start.Length; i++)
            {
                var card = game.Place(caster, start[i], ZoneType.Library);
                library.RemoveCard(card);
                library.InsertCardAt(i, card);
            }
            if (harvest) game.Script(caster).QueueMode(0);
            var before = library.CardsView.ToArray();
            return (Caster: caster, Revealed: before[..3], Hidden: before[3..], ToHand: harvest ? [before[2]] : before[..3]);
        }).ToArray();

        return new(
            () => Describe(expected.Select(row =>
            {
                var library = row.Caster.Zones.Library.CardsView;
                IEnumerable<Guid> bottom = harvest ? library.TakeLast(2).Select(card => card.InstanceId).Order() : [];
                var top = harvest ? library.SkipLast(2) : library;
                return $"{Order(reveals.Where(e => e.Player == row.Caster).Select(e => e.Card))};{Order(top)};"
                    + $"{string.Join(",", bottom)};{Order(row.Revealed.Where(card => card.Zone == ZoneType.Hand))}";
            }), draws.Count),
            Describe(expected.Select(row =>
                $"{Order(row.Revealed)};{Order(row.Hidden)};"
                + $"{(harvest ? string.Join(",", row.Revealed.Take(2).Select(card => card.InstanceId).Order()) : "")};{Order(row.ToHand)}"), 0));

        static string Order(IEnumerable<ICard> cards) => string.Join(",", cards.Select(card => card.InstanceId));
        static string Describe(IEnumerable<string> rows, int draws) => $"{draws}/{string.Join(" | ", rows)}";
    }
}
