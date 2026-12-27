using Majik.Core.Cards;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ShuffleRedrawSpellGame : BoardSpellGame
{
    internal override string Row => "shuffle-redraw";
    internal override string Words => "each player shuffles their hand and graveyard into their library, then draws seven cards";
    internal override IEnumerable<string> OtherWords =>
    [
        "each player discards their hand, then draws seven cards",
        "each player may shuffle their hand and graveyard into their library, then draws seven cards",
        "each player shuffles their hand and graveyard into their library, then draws up to seven cards",
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var target = words.StartsWith("target player ", StringComparison.Ordinal);
        var everyone = words.StartsWith("each player ", StringComparison.Ordinal);
        var opponents = words.StartsWith("each opponent ", StringComparison.Ordinal);
        var hand = words.Contains("hand", StringComparison.Ordinal);
        var graveyard = words.Contains("graveyard", StringComparison.Ordinal);
        var tail = words.LastIndexOf("draw", StringComparison.Ordinal);
        var count = tail < 0 ? 0 : CardCount.Read(words.AsSpan(words.IndexOf(' ', tail) + 1))
            ?? (hand ? 1 : 0) + (graveyard ? 1 : 0);
        var placedCards = new HashSet<ICard>();
        var expectedCards = new HashSet<ICard>();
        foreach (var player in game.Players)
        {
            for (var i = 0; i < count * casters.Count; i++)
                game.Place(player, "Plains", ZoneType.Library);
            var held = game.Place(player, "Island", ZoneType.Hand);
            var buried = game.Place(player, "Mountain", ZoneType.Graveyard);
            placedCards.Add(held);
            placedCards.Add(buried);
            var named = everyone || (target ? player == foe
                : opponents ? casters.Any(caster => caster != player) : casters.Contains(player));
            if (named && hand) expectedCards.Add(held);
            if (named && graveyard) expectedCards.Add(buried);
        }
        var shuffles = game.Record<LibraryShuffledEvent>();
        // A shuffle-only paragraph can compose with a separate draw by the spell's controller.
        var drawn = tail < 0 ? null : game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        var moved = game.Record<CardMovedEvent>();
        var affected = casters.Sum(caster => everyone ? game.Players.Count :
            opponents ? game.Players.Count - 1 : 1);
        return new Board(
            () => $"{shuffles.Count}:{drawn?.Count ?? 0}:{discarded.Count}:{MovedAsPrinted()}",
            $"{affected}:{affected * count}:0:True")
        {
            Chosen = target ? [foe] : [],
            Named = target ? game.Players.Cast<object>().ToArray() : null,
        };

        bool MovedAsPrinted() => expectedCards.SetEquals(moved.Where(e => e.ToZone == ZoneType.Library
            && e.FromZone is ZoneType.Hand or ZoneType.Graveyard
            && placedCards.Contains(e.Card)).Select(e => e.Card));
    }
}
