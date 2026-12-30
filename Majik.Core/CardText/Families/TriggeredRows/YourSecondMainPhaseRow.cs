using Majik.Core.Definitions;
using Majik.Core.StateMachine;

namespace Majik.Core.CardText.Families;

/// <summary>The controller's second main phase (CR 505.1a, 505.1b, 603.2).</summary>
internal sealed class YourSecondMainPhaseRow : TriggerEventRow
{
    internal override string Id => "your-second-main-phase";
    internal override bool ReservesRecords => true;
    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.YourStep { Step: StepStateType.PostCombatMain };
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent;
    internal override bool AcceptsControllerOnlyInstructions => false;
    internal override bool AcceptsInstruction(EffectDef effect) => effect is EffectDef.SearchForLands { To: FoundLandsGo.IntoYourGraveyard };
}
