using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceCounterAbsenceConditionGame : TriggerConditionGame
{
    internal override string Id => "source-counter-absence";
    internal override IReadOnlyList<string> Texts =>
        ["this creature doesn't have a +1/+1 counter on it", "this creature has no charge counters on it"];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        var source = you.Zones.Battlefield.CardsView.OfType<Permanent>().Single();
        var kind = text.Contains("+1/+1", StringComparison.Ordinal) ? CounterType.PlusOnePlusOne : CounterType.Charge;
        if (met) source.Counters.Remove(kind, source.Counters.Count(kind));
        else if (source.Counters.Count(kind) == 0) source.Counters.Add(kind, 1);
    }
}
