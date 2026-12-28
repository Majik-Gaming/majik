using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class OptionalTopRevealSpellGame : BoardSpellGame
{
    internal const string RowId = "scry-then-optional-reveal";
    internal override string Row => RowId;

    internal override string Words =>
        "scry 3, then you may reveal the top card of your library. If a creature card is revealed this way, draw a card";

    internal override IEnumerable<string> OtherWords =>
    [
        "scry 3, then reveal the top card of your library. If a creature card is revealed this way, draw a card",
        "scry 3, then you may reveal the top card of your library. If a creature card is revealed this way, draw a card. Draw a card",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var revealed = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var expected = new List<ICard>();
        foreach (var caster in casters)
        {
            var creature = game.Place(caster, "Grizzly Bears", ZoneType.Library);
            // Put the creature within the first three without changing the other cards' relative order.
            caster.Zones.Library.RemoveCard(creature);
            caster.Zones.Library.InsertCardAt(2, creature);
            var looked = caster.Zones.Library.CardsView.Take(3).ToArray();
            game.Script(caster).QueueScryDecision(new ScryAction.ScryDecision(looked.Where(c => c != creature).ToArray(), [creature]));
            game.Script(caster).QueueYesNo(true);
            expected.Add(creature);
        }

        return new(
            () => Describe(revealed.Where(e => e.Viewers is null).Select(e => e.Card), draws.Select(e => e.Card)),
            Describe(expected, expected));

        static string Describe(IEnumerable<ICard> shown, IEnumerable<ICard> drawn) =>
            string.Join(",", shown.Select(c => c.InstanceId).Order()) + "/" + string.Join(",", drawn.Select(c => c.InstanceId).Order());
    }
}
