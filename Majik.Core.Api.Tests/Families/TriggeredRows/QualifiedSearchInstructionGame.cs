using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class QualifiedSearchInstructionGame : TriggerInstructionGame
{
    internal const string Example =
        "search your library and/or graveyard for a basic land card or a card named Mind Stone, reveal it, and put it into your hand. If you search your library this way, shuffle";

    internal override string Id => "qualified-search";
    internal override IReadOnlyList<string> Words =>
    [
        Example,
        "you may search your library and/or graveyard for a card named Mind Stone, reveal it, then put it into your hand. If you search your library this way, shuffle",
    ];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at.Id is "self-entry-or-attack" or "self-entry" ? null : "The search is proved on its own entry and attack.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        for (var i = 0; i < 4; i++) game.Place(you, "Mind Stone", ZoneType.Graveyard);
        for (var i = 0; i < 4; i++) game.Script(you).QueueMode(2);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var revealed = game.Record<CardRevealedEvent>();
        var moves = game.Record<CardMovedEvent>();
        return times =>
        {
            Assert.Equal(times, revealed.Count(e => e.Player == you && e.From == ZoneType.Graveyard && e.Card.Name == "Mind Stone"));
            Assert.Equal(times, moves.Count(e => e.ArrivedCard.Owner == you && e.FromZone == ZoneType.Graveyard
                && e.ToZone == ZoneType.Hand && e.ArrivedCard.Name == "Mind Stone"));
        };
    }
}
