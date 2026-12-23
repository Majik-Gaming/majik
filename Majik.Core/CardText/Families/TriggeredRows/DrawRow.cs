using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Draw one to three cards (CR 121.1); "you may" for one card (CR 603.5).</summary>
internal sealed class DrawRow : TriggerInstructionRow
{
    internal override string Id => "draw";
    internal override bool Records(EffectDef effect) => effect is EffectDef.Draw;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 or 2 or 3 } };
    internal override bool MayBeOptional(EffectDef effect) => effect is EffectDef.Draw { Count: QuantityDef.Fixed { Value: 1 } };
}
