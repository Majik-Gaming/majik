using Majik.Core.Costs;
using Majik.Core.Counters;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>CR 118.3, 122.5, 602.2b. Remove a fixed number of named counters from the ability's source.</summary>
    public sealed record RemoveCounters(CounterType Counter, int Count, string PrintedReference) : CostDef
    {
        internal override int PointsGivenUp(Cards.Permanent source) => 1;

        // The source dies of losing the counter.
        internal override bool BotKeeps(Players.Agents.BotCostQuestion question) => Counter == CounterType.PlusOnePlusOne
            && question.Source.IsEffectivelyCreature() && question.Source.GetEffectiveToughness() - Count <= question.Source.MarkedDamage;

        internal override ICost Bind(CostContext context) => AdditionalCost.RemoveCounters(context.Permanent, Counter, Count);
    }
}
