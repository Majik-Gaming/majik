using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"you get {E}{E}" (CR 107.14, 122.1b): the controller of the ability gets the energy counters.</summary>
internal sealed class GainEnergyRow : TriggerInstructionRow
{
    internal override string Id => "gain-energy";

    internal override bool UsesOnlyController => true;

    internal override bool Records(EffectDef effect) => effect is EffectDef.GainEnergy;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.GainEnergy { Amount: > 0 };

    internal override bool Joins(EffectDef effect) => true;
}
