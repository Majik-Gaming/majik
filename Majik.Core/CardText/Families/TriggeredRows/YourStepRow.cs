using Majik.Core.Definitions;
using Majik.Core.StateMachine;

namespace Majik.Core.CardText.Families;

/// <summary>"At the beginning of your upkeep", "of your end step" and "of combat on your turn" (CR 503.1a, 513.1a,
/// 507.2, 603.2).</summary>
internal sealed class YourStepRow : TriggerEventRow
{
    internal override string Id => "your-step";

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once
        | (trigger is TriggerDef.YourStep { Step: StepStateType.Upkeep } ? TriggerOffer.Host : TriggerOffer.None);

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.YourStep
    {
        Step: StepStateType.Upkeep or StepStateType.End or StepStateType.BeginningOfCombat,
    };
}
