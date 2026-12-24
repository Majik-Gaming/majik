using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"untap up to five lands" (CR 608.2d): chosen as the ability resolves. Nothing is targeted.</summary>
internal sealed class UntapChosenRow : TriggerInstructionRow
{
    internal override string Id => "untap-chosen";

    internal override bool Records(EffectDef effect) => effect is EffectDef.UntapChosen;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.UntapChosen;

    internal override bool Joins(EffectDef effect) => false;
}
