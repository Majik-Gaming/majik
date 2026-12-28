using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WholeHandRedrawInstructionGame : TriggerInstructionGame
{
    private const string Fixed = "discard your hand, then draw three cards";
    private const string Optional = "you may discard your hand. If you do, draw a card for each card discarded this way";

    internal override string Id => "whole-hand-redraw";
    internal override IReadOnlyList<string> Words => [Fixed, Optional];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is PlayerDrawsEventGame ? PlayerDrawsEventGame.DrawAgain(head) : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        game.Place(you, "Forest", ZoneType.Hand);
        foreach (var player in game.Players)
            for (var i = 0; i < 24; i++) game.Place(player, "Island", ZoneType.Library);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var held = you.Zones.Hand.Count;
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        return times =>
        {
            var perTrigger = words == Fixed ? 3 : held;
            Assert.Equal(times * perTrigger, drawn.Count(e => e.Player == you));
            var batches = discarded.Where(e => e.Source == source).GroupBy(e => e.Together)
                .Select(batch => batch.Count()).ToArray();
            if (times == 0)
                Assert.Empty(batches);
            else if (held > 0)
                Assert.Equal(new[] { held }.Concat(Enumerable.Repeat(perTrigger, times - 1)), batches);
            else
                Assert.Equal(Enumerable.Repeat(perTrigger, times - 1).Where(count => count > 0), batches);
        };
    }
}
