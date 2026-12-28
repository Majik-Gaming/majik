using System.Globalization;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SupportCountersEffectGame : TriggeredEffectGame
{
    internal override string Id => "support";

    internal override (string Trigger, string Effect) Example => ("When this creature enters", "support 2");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect.StartsWith("support ", StringComparison.Ordinal)
        && int.TryParse(effect.AsSpan("support ".Length), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
        && TargetPhraseFamily.NumberWord(count) is { } number
            ? new(trigger, $"each of up to {number} other target creatures", 0, 0, [], null, 0, []) { Own = this }
            : null;

    internal override bool Aims => true;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        Assert.All(named, target => Assert.Equal(firings * (words.Doubler == you ? 2 : 1),
            target.Counters.Count(CounterType.PlusOnePlusOne)));
    }
}
