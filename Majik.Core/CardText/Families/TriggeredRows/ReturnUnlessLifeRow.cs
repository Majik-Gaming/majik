using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>During the named player's upkeep they may pay life to keep their permanents (CR 118.12a).</summary>
internal sealed class ReturnUnlessLifeRow : TriggerInstructionRow
{
    private const string Pay = "that player may pay ";
    private const string IfNot = ". If they don't, they return ";
    private const string Unless = " unless they pay ";
    private const string ThatPlayerReturns = "that player returns ";

    internal override string Id => "return-unless-life";

    internal override bool Records(EffectDef effect) => effect is EffectDef.MayPay
        { Who: Affected.TriggeringPlayer, Otherwise: EffectDef.ReturnChosenToOwnersHand };

    internal override bool Matches(EffectDef effect) => Records(effect) && effect is EffectDef.MayPay
    {
        Who: Affected.TriggeringPlayer { Wording: EventPlayerWording.ThatPlayer, SaysThem: false },
        Price: CostDef.Life { Amount: > 0 }, Then: null,
        Otherwise: EffectDef.ReturnChosenToOwnersHand { Who: Drawers.TriggeringPlayer, Count: 1, UpTo: false },
        Form: EffectDef.PaymentForm.Unless or EffectDef.PaymentForm.IfPaid,
    };

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is TriggerDef.EachUpkeep { NamesEachPlayer: true } && condition is null;

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Player;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Pay, StringComparison.Ordinal)
            && !text.StartsWith(ThatPlayerReturns, StringComparison.Ordinal)) return null;
        var ifPaid = text.StartsWith(Pay, StringComparison.Ordinal);
        var separator = ifPaid ? IfNot : Unless;
        var cut = text.IndexOf(separator, StringComparison.Ordinal);
        if (cut < (ifPaid ? Pay.Length : ThatPlayerReturns.Length)) return null;
        var cost = ifPaid ? text[Pay.Length..cut] : text[(cut + separator.Length)..];
        var instruction = ifPaid ? ThatPlayerReturns + text[(cut + separator.Length)..] : text[..cut];
        if (ResolutionCostWords.Read("pay " + cost, phrase, session) is not CostDef.Life price
            || ReturnYouControlWords.Read(phrase with { Text = instruction }, session) is not { } returned)
            return null;
        var effect = new EffectDef.MayPay(price, otherwise: returned, who: new Affected.TriggeringPlayer(),
            form: ifPaid ? EffectDef.PaymentForm.IfPaid : EffectDef.PaymentForm.Unless);
        return Matches(effect) ? effect : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        var paid = (EffectDef.MayPay)effect;
        if (ReturnYouControlWords.Write((EffectDef.ReturnChosenToOwnersHand)paid.Otherwise!) is not { } returned) return null;
        var cost = renderer.Render(NodeKind.Cost, paid.Price)["Pay ".Length..];
        return paid.Form == EffectDef.PaymentForm.Unless ? returned + Unless + cost
            : Pay + cost + IfNot + returned[ThatPlayerReturns.Length..];
    }
}
