using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Move the exact source object from its graveyard to exile (CR 400.7, 701.13a).</summary>
internal sealed class ExileSourceFromGraveyardRow : TriggerInstructionRow
{
    internal const string Words = "exile this card";

    internal override string Id => "exile-source-from-graveyard";
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.SourceGraveyard;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.ExileSourceFromGraveyard;
    internal override bool Records(EffectDef effect) => Matches(effect);
    internal override bool Joins(EffectDef effect) => false;
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        condition is ConditionDef.SourceInZone { Zone: ZoneType.Graveyard };
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text == Words ? new EffectDef.ExileSourceFromGraveyard() : null;
    internal override string? Render(EffectDef effect, IRenderer renderer) => Matches(effect) ? Words : null;
}
