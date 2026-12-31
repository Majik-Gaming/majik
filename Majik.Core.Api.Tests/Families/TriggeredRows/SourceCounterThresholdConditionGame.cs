using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceCounterThresholdConditionGame : TriggerConditionGame
{
    private const string Three = "this creature has fewer than three charge counters on it";
    internal override string Id => "source-counter-threshold";
    internal override IReadOnlyList<string> Texts =>
        ["this creature doesn't have a +1/+1 counter on it", "this creature has no charge counters on it", Three];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var source = you.Zones.Battlefield.CardsView.OfType<Permanent>().Single();
        var kind = text.Contains("+1/+1", StringComparison.Ordinal) ? CounterType.PlusOnePlusOne : CounterType.Charge;
        var below = text == Three ? 3 : 1;
        var change = (met ? below - 1 : below) - source.Counters.Count(kind);
        if (change < 0) source.Counters.Remove(kind, -change);
        if (change > 0) source.Counters.Add(kind, change);
    }
}
