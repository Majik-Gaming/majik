using Majik.Core.Definitions;
using Majik.Core.StateMachine;

namespace Majik.Core.CardText.Families;

/// <summary>The controller's first main phase (CR 505.1a, 603.2).</summary>
internal sealed class YourFirstMainPhaseRow : TriggerEventRow
{
    internal override string Id => "your-first-main-phase";
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once;
    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.YourStep { Step: StepStateType.PreCombatMain };

    internal override bool AcceptsInstruction(EffectDef effect) =>
        effect is EffectDef.ExileTargetThenByType or EffectDef.AddFixedMana or EffectDef.AddManaOfChosenColor;
}
