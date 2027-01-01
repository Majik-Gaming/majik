using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 603.4, 701.54e. Read the current designation at both intervening checks.</summary>
    public sealed record NoRingBearer : ConditionDef
    {
        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("This condition reads the player's current designation.");

        internal override bool Holds(EffectContext context) => None(context.Controller);
        internal override bool Holds(Permanent source, Player you) => None(you);
        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => static firing => None(firing.Controller);
        private static bool None(Player player) => player.Ring?.RingBearer is null;
    }

    /// <summary>CR 400.7, 603.4, 701.54a. Compare the object chosen at the event with the original source.</summary>
    public sealed record ChoseOtherRingBearer(string Self) : ConditionDef
    {
        internal override bool AsksTheEventObject => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("This condition names the creature chosen at the temptation.");

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() =>
            static firing => Other(firing.TriggeringObject, firing.SourceObject);

        internal override bool Holds(EffectContext context) =>
            Other(context.Resolution.TriggeringObject, context.Resolution.SourceObject);

        private static bool Other(TriggeringObject? chosen, ObjectRef? source) =>
            chosen is not null && source is not null && chosen.Object != source;
    }
}
