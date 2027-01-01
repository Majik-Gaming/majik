using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DiscardThenDrawInstructionGame : TriggerInstructionGame
{
    private const string Redraw = "that player discards a card at random. If the player does, they draw a card";

    internal override string Id => "discard-then-draw";
    internal override IReadOnlyList<string> Words => [Redraw];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        at is WatchedDamageEventGame ? [WatchedDamageEventGame.SelfHitsPlayer] : [];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var damaged = Opponents(game, you)[^1];
        game.Place(damaged, "Island", ZoneType.Hand);
        game.Place(damaged, "Forest", ZoneType.Library);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var damaged = Opponents(game, you)[^1];
        var discarded = game.Record<DiscardedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        return times =>
        {
            Assert.Equal(times, discarded.Count);
            Assert.All(discarded, item => Assert.Same(damaged, item.Player));
            Assert.Equal(times, drawn.Count);
            Assert.All(drawn, item => Assert.Same(damaged, item.Player));
        };
    }
}
