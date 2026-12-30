using Majik.Core.Costs;
using Majik.Core.Counters;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>CR 118.3, 122.5, 602.2b. Remove a fixed number of named counters from the ability's source.</summary>
    public sealed record RemoveCounters(CounterType Counter, int Count, string PrintedReference) : CostDef
    {
        internal override int PointsGivenUp(Cards.Permanent source) => 1;

        /// <summary>Whether the source dies of losing the counters (CR 704.5f, 704.5g).</summary>
        internal bool TakesItsSource(Cards.Permanent source) => Counter == CounterType.PlusOnePlusOne
            && source.IsEffectivelyCreature() && source.GetEffectiveToughness() - Count <= source.MarkedDamage;

        // Damage to a chosen target is weighed against the source where its target is chosen; for anything else the source is
        // kept unless it is leaving anyway.
        internal override bool BotKeeps(Players.Agents.BotCostQuestion question) => TakesItsSource(question.Source)
            && !Players.Agents.TargetedDamageActivationPolicy.Judges(question.Ability)
            && !Players.Agents.SacrificeSituation.IsDoomed(question.Source);

        internal override ICost Bind(CostContext context) => AdditionalCost.RemoveCounters(context.Permanent, Counter, Count);
    }
}
