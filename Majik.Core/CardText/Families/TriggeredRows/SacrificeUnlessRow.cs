using Majik.Core.Definitions;
using Majik.Core.StateMachine;

namespace Majik.Core.CardText.Families;

/// <summary>"Sacrifice [the source] unless you pay or sacrifice" on entry, attack or upkeep (CR 118.12a, 701.21a).</summary>
internal sealed class SacrificeUnlessRow : TriggerInstructionRow
{
    private const string Sacrifice = "sacrifice ";
    private const string Unless = " unless you ";

    internal override string Id => "sacrifice-unless";
    internal override bool Records(EffectDef effect) => effect is EffectDef.MayPay
        { Form: EffectDef.PaymentForm.Unless, Otherwise: EffectDef.SacrificeSource };

    internal override bool Matches(EffectDef effect) => Records(effect) && effect is EffectDef.MayPay
        { Who: null, Then: null } offer && IsPrice(offer.Price);

    private static bool IsPrice(CostDef cost) => ActivationCostRows.IsFixedMana(cost)
        || cost is CostDef.ReturnPermanents
        || cost is CostDef.Sacrifice sacrifice && ResolutionCostWords.ReadsSacrifice(sacrifice);

    internal override TriggerOffer Needs(EffectDef effect) =>
        ((EffectDef.MayPay)effect).Otherwise is EffectDef.SacrificeSource { Object.PrintedReference: "it" }
            ? TriggerOffer.Source | TriggerOffer.It : TriggerOffer.Source;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is TriggerDef.EntersSelf or TriggerDef.YourStep { Step: StepStateType.Upkeep }
        || trigger is TriggerDef.AttacksSelf { While: null } && ((EffectDef.MayPay)effect).Price is CostDef.Sacrifice;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(Sacrifice, StringComparison.Ordinal)) return null;
        var cut = phrase.Text.IndexOf(Unless, Sacrifice.Length, StringComparison.Ordinal);
        if (cut <= Sacrifice.Length) return null;
        var self = phrase.Text[Sacrifice.Length..cut];
        if (self == "it" ? phrase.Referent != Referent.Source : !SelfReference.IsWholeReference(self, phrase.Card))
            return null;
        return ResolutionCostWords.Read(phrase.Text[(cut + Unless.Length)..], phrase, session) is { } price && IsPrice(price)
            ? new EffectDef.MayPay(price, otherwise: new EffectDef.SacrificeSource(new Affected.ThisObject(self)),
                form: EffectDef.PaymentForm.Unless)
            : null;
    }

    internal override string Render(EffectDef effect, IRenderer renderer)
    {
        var price = ((EffectDef.MayPay)effect).Price;
        var words = renderer.Render(NodeKind.Cost, price);
        return $"{Sacrifice}{effect.SelfWords}{Unless}" + (price is CostDef.Mana ? "pay " + words : SliceInfo.Lower(words));
    }
}
