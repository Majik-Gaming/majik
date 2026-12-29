using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 400.7, 602.5, 608.2h. The specified incarnation of this ability's source entered this turn.</summary>
    public sealed record SourceEnteredThisTurn(string Subject, bool SpellsOutBattlefield = false) : ConditionDef
    {
        internal override bool AsksTheSource => true;

        internal override ObjectFilter AsFilter() => new ObjectFilter.EnteredThisTurn(SpellsOutBattlefield);

        internal override bool Holds(EffectContext context) =>
            (context.Resolution.SourceObject ?? (context.Source as Permanent)?.Ref) is { } source
            && context.Controller.Game?.Services.TurnState.DidEnterThisTurn(source) == true;

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => static firing =>
            (firing.SourceObject ?? (firing.Source as Permanent)?.Ref) is { } source
            && firing.Controller.Game?.Services.TurnState.DidEnterThisTurn(source) == true;
    }
}
