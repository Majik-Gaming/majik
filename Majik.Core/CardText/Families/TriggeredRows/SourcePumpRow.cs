using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>The source gets +N/+N until end of turn (CR 514.2).</summary>
internal sealed class SourcePumpRow : TriggerInstructionRow
{
    internal override string Id => "source-pump";
    internal override InstructionHost JoinedHosts => InstructionHost.Trigger;
    internal override bool MatchesJoined(EffectDef effect) => effect is EffectDef.ModifyPt pump && IsPump(pump);
    internal override TriggerOffer Needs(EffectDef effect) => Changes((effect as EffectDef.ModifyPt)?.Who ?? TurnChangeRows.Of(effect)?.Who)
        | (effect is EffectDef.WhereX bound ? TurnChangeInstructionRow.AmountNeeds(bound.Amount) : TriggerOffer.None);
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.WhereX { Amount: QuantityDef.SacrificedPower };

    internal override bool Records(EffectDef effect) => effect is EffectDef.ModifyPt or EffectDef.WhereX { AmountPlacement: not null };
    internal override bool Matches(EffectDef effect) => effect is EffectDef.ModifyPt pump && IsPump(pump)
        || effect is EffectDef.WhereX { AmountPlacement: not null, Then: EffectDef.ModifyPt }
        && TurnChangeRows.Of(effect)?.Who is Affected.ThisObject;

    internal static bool IsPump(EffectDef.ModifyPt pump) =>
        pump is { Who: Affected.ThisObject, Power: QuantityDef.Fixed, Toughness: QuantityDef.Fixed }
        && pump.Duration == DurationDef.UntilEndOfTurn;
}
