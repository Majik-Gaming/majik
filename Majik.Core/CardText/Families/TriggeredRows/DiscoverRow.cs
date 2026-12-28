using Majik.Core.Definitions;
using Majik.Core.StateMachine;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.3a, 608.2g, 701.57. A trigger's controller discovers the printed amount.
/// The watched draw has a fixed ordinal, so casting the exiled card cannot repeat it in the same turn.</summary>
internal sealed class DiscoverRow : TriggerInstructionRow
{
    internal override string Id => "discover";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Discover;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Discover { Amount: QuantityDef.Fixed, Then: null };

    internal override bool Joins(EffectDef effect) => false;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        condition is null && trigger is (TriggerDef.PlayerDraws { Who: TriggerPlayer.You, Nth: not null }
            or TriggerDef.EntersSelf or TriggerDef.DiesSelf or TriggerDef.EntersOrAttacksSelf
            or TriggerDef.YourStep { Step: StepStateType.End })
        || condition is ConditionDef.SourceWasCastByYou && trigger is TriggerDef.EntersSelf;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => DiscoverEffectFamily.ReadInstruction(phrase.Text);
}
