using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"counter that spell" after a cast (CR 701.6a). The cast's game asserts that the spell is in the graveyard;
/// nothing else changes.</summary>
internal sealed class CounterCastEffectGame : TriggeredEffectGame
{
    internal override string Id => "counter-cast";
    internal override (string Trigger, string Effect) Example => ("Whenever a player casts a spell", CounterCastRow.Words);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger.StartsWith("Whenever ", StringComparison.Ordinal) && trigger.Contains(" cast", StringComparison.Ordinal)
            && effect == CounterCastRow.Words
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this } : null;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        Assert.Equal(1, firings);
        SameSeats(was, now);
    }
}
