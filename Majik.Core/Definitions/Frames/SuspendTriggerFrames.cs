using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record TriggerDef
{
    internal sealed record SuspendEvent(SuspendTrigger Kind) : TriggerDef
    {
        internal override string Words => Kind == SuspendTrigger.Upkeep
            ? "Suspend — remove a time counter"
            : "Suspend — you may cast this card";

        internal override ITriggerCondition Bind(ICard source, Player builtFor) =>
            SuspendAbility.ConditionOf(Kind, builtFor);
    }
}

public abstract partial record ConditionDef
{
    internal sealed record SuspendObject(bool NeedsCounter) : ConditionDef
    {
        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("Suspend checks the exact exile object named by its trigger.");

        internal override bool AsksTheEventObject => true;

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() =>
            firing => firing.TriggeringObject is { } named && SuspendAbility.StillExiled(named)
                && (!NeedsCounter || named.Card.IsSuspended);
    }
}

public abstract partial record EffectDef
{
    internal sealed record ResolveSuspend(SuspendTrigger Kind) : EffectDef
    {
        internal override string TriggerKeyword => SuspendAbility.Keyword;

        internal override ValueTask Resolve(EffectContext context) => Kind == SuspendTrigger.Upkeep
            ? SuspendAbility.RemoveAsync(context.Resolution)
            : SuspendAbility.OfferCastAsync(context.Resolution);
    }
}
