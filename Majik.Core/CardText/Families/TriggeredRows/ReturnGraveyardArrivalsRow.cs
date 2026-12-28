using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Return the cards that arrived this turn to hand (CR 400.7, 404.1, 608.2c).</summary>
internal sealed class ReturnGraveyardArrivalsRow : TriggerInstructionRow
{
    internal override string Id => "return-graveyard-arrivals";
    internal override bool UsesOnlyController => true;
    internal override bool Records(EffectDef effect) =>
        effect is EffectDef.ReturnFromGraveyard { Who: Affected.YourGraveyardCards, To: ReturnTo.Hand };
    internal override bool Matches(EffectDef effect) => GraveyardArrivalGroup.PrintHand(effect) is not null;
    internal override bool Joins(EffectDef effect) => false;
    internal override bool MayBeOptional(EffectDef effect) => true;
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => GraveyardArrivalGroup.ReadHand(phrase.Text);
    internal override string? Render(EffectDef effect, IRenderer renderer) => GraveyardArrivalGroup.PrintHand(effect);
}
