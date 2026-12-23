using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The source gets +N/+N and gains keywords until end of turn (CR 608.2c).</summary>
internal sealed class SourcePumpAndKeywordsRow : TriggerInstructionRow
{
    internal override string Id => "source-pump-and-keywords";
    internal override TriggerOffer Needs(EffectDef effect) =>
        Changes((effect is EffectDef.Sequence { Steps: [EffectDef.ModifyPt pump, ..] } ? pump : null)?.Who);
    internal override bool Records(EffectDef effect) =>
        effect is EffectDef.Sequence { Steps: [EffectDef.ModifyPt, EffectDef.GrantKeywords] };
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.Sequence { Steps: [EffectDef.ModifyPt first, EffectDef.GrantKeywords then] }
        && SourcePumpRow.IsPump(first) && SourceKeywordsRow.IsGrant(then) && first.Who == then.Who;
}
