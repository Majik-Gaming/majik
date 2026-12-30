using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RevealedHandInstructionGame : TriggerInstructionGame
{
    internal override string Id => "revealed-hand";

    internal override IReadOnlyList<string> Words =>
    [
        "target opponent reveals their hand. You choose a nonland card from it and exile that card",
        "target opponent reveals their hand. You choose a nonland card from it. That player discards that card",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var target = Opponents(game, you)[0];
        for (var i = 0; i < 8; i++)
        {
            game.Place(target, QualifiedCard(words), ZoneType.Hand);
            game.Script(you).QueueTargets([target]);
        }
        game.Place(target, "Island", ZoneType.Hand);
    }

    private static string QualifiedCard(string words) => words.Contains("instant", StringComparison.Ordinal)
        ? "Lightning Bolt" : "Grizzly Bears";

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var target = Opponents(game, you)[0];
        var cards = target.Zones.Hand.GetCards().Where(card => card.Name == QualifiedCard(words)).ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        var exile = words.EndsWith("exile that card", StringComparison.Ordinal);
        return times =>
        {
            var destination = exile ? ZoneType.Exile : ZoneType.Graveyard;
            var moved = cards.Count(card => card.Zone == destination);
            if (moved != times) Assert.Fail($"{source.Name}: expected {times} cards from the revealed hand in {destination}, found {moved}.");
            Assert.All(reveals.Where(e => e.From == ZoneType.Hand), e => Assert.Null(e.Viewers));
            if (times > 0) Assert.Contains(reveals, e => e.Card.Name == "Island" && e.From == ZoneType.Hand);
        };
    }
}
