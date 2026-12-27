using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Two independently announced creatures fight as the source's entry trigger resolves (CR 603.3d, 701.14).</summary>
internal sealed class TargetedFightRow : TriggerInstructionRow
{
    internal override string Id => "targeted-fight";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Fight;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Fight { First: 0, Second: 1 };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.Fight fight && targets is [var mine, var theirs]
        && mine == TargetedFightEffectFamily.OtherOwnCreature
        && (fight.MayFight ? theirs == TargetedFightEffectFamily.OpponentCreature
            : theirs.Description == TargetedFightEffectFamily.UpToOpposed)
        && TargetedFightEffectFamily.Matches(fight, targets);

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is TriggerDef.EntersSelf && condition is null;

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.SelfCreatureEntry;

    internal override bool Joins(EffectDef effect) => false;
}
