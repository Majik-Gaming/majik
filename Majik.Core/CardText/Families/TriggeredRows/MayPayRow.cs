using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You may pay {mana} / tap N untapped permanents / sacrifice a permanent. If you do, [instruction]" (CR 118.12).
/// The instruction's targets are chosen as the ability is put on the stack (CR 603.3d). A variable tap price binds X
/// for the joined instructions (CR 107.3f). "When you do" is a reflexive trigger (CR 603.12).
/// </summary>
internal sealed class MayPayRow : TriggerInstructionRow
{
    private const string Offer = "you may ";
    private const string Pay = "pay ";
    private const string Sacrifice = "sacrifice ";
    private const string Tap = "tap ";
    private const string IfYouDo = ". If you do, ";

    internal override string Id => "may-pay";

    internal override bool SaysItsOwnMay => true;

    internal override bool Records(EffectDef effect) => effect is EffectDef.MayPay
        { Form: EffectDef.PaymentForm.IfPaid, Who: null, Then: not null, Otherwise: null };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.MayPay paid
        && Records(paid) && ResolutionCostWords.Matches(paid.Price)
        && (paid.ChoosesX ? BoundXSteps.IsAttackPayment(paid.Then!) : Inner(paid.Then!) is not null);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.MayPay { ChoosesX: true } ? targets.Count == 0
            : Inner(((EffectDef.MayPay)effect).Then!)!.Takes(((EffectDef.MayPay)effect).Then!, targets);

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var paid = (EffectDef.MayPay)effect;
        if (paid.ChoosesX) return TriggerOffer.Source | TriggerOffer.Attack;
        var needs = Inner(paid.Then!)!.Needs(paid.Then!);
        return paid.Price is CostDef.SacrificeSelf self ? needs | Named(self.PrintedReference, TriggerOffer.SourcePermanent) : needs;
    }

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition)
    {
        var paid = (EffectDef.MayPay)effect;
        var offered = paid.Price;
        if (paid.Then is EffectDef.AttachSource attach)
            return offered is CostDef.Mana && AttachSourceRow.OffersBearer(trigger, attach);
        // A cast or combat hit can trigger a battlefield source whose controller can sacrifice it
        // on resolution (CR 118.12, 510.3a, 601.2i, 701.21a).
        if (offered is CostDef.SacrificeSelf) return trigger is TriggerDef.CombatDamageSelf or TriggerDef.SpellCast;

        // A sacrifice can fire its own watched departure or sacrifice again (CR 603.2, 603.10a).
        // The older prices keep their proved pairs.
        return offered is not CostDef.Sacrifice price
            || ResolutionCostWords.OriginalSacrifice(price)
            || trigger is not (TriggerDef.ObjectLeaves or TriggerDef.Sacrifices);
    }

    internal static bool MayBindX(string body) => body.Contains("you may tap X ", StringComparison.Ordinal);

    internal static bool Binds(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.MayPay { ChoosesX: true } && WatchedEventPartition.Matches(frame);

    // A paid instruction needs its own source form to retain the exact triggering spell (CR 608.2h).
    private static TriggerInstructionRow? Inner(EffectDef then) =>
        then is EffectDef.MayPay or EffectDef.InsteadIf || then.NamesTriggeringCast ? null : TriggerProduct.InstructionOf(then);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (ReadOffer(phrase, session) is not (var price, var rest)) return null;
        if (price is CostDef.TapPermanents { ChoosesX: true })
            return OrderedSteps.Read(rest, session, BoundXSteps.Payment) is { } bound && BoundXSteps.IsAttackPayment(bound)
                ? new EffectDef.MayPay(price, bound) : null;
        var then = TriggerProduct.ReadOwnWords(rest, session, Words.Rows)
            ?? session.Read<EffectDef>(NodeKind.Effect, rest)
            ?? session.Read<EffectDef>(NodeKind.Effect, rest with { Text = SliceInfo.Sentence(rest.Text) });
        return then is null || then.NamesTriggeringCast ? null : new EffectDef.MayPay(price, then);
    }

    internal static (CostDef Price, Phrase Then)? ReadOffer(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!StartsOffer(text)) return null;
        var at = text.IndexOf(IfYouDo, StringComparison.Ordinal);
        if (at <= Offer.Length)
            return null;
        var cost = text[Offer.Length..at];
        var words = text[(at + IfYouDo.Length)..];
        if (words.StartsWith(Offer, StringComparison.Ordinal) || ResolutionCostWords.Read(cost, phrase, grammar) is not { } price)
            return null;
        return (price, phrase with { Text = words });
    }

    internal static bool StartsOffer(string text) => text.StartsWith(Offer, StringComparison.Ordinal)
        && (text.AsSpan(Offer.Length).StartsWith(Pay, StringComparison.Ordinal)
            || text.AsSpan(Offer.Length).StartsWith(Tap, StringComparison.Ordinal)
            || text.AsSpan(Offer.Length).StartsWith(Sacrifice, StringComparison.Ordinal));

    internal static bool ReadsSacrifice(CostDef.Sacrifice cost) =>
        ResolutionCostWords.OriginalSacrifice(cost);

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        var paid = (EffectDef.MayPay)effect;
        var then = paid.ChoosesX
            ? OrderedSteps.Render((EffectDef.Instructions)paid.Then!, renderer, BoundXSteps.Payment)
            : TriggerProduct.RenderOwnWords(paid.Then!, renderer) ?? renderer.Render(NodeKind.Effect, paid.Then!);
        if (then is null) return null;
        // A family that reads a sentence of its own prints it capitalised; here it is the middle of one.
        if (then.StartsWith("Regenerate ", StringComparison.Ordinal)) then = SliceInfo.Lower(then);
        return RenderOffer(paid.Price, then, renderer);
    }

    internal static string RenderOffer(CostDef price, string then, IRenderer renderer)
    {
        var cost = renderer.Render(NodeKind.Cost, price);
        return Offer + (price is CostDef.Mana ? Pay + cost : SliceInfo.Lower(cost)) + IfYouDo + then;
    }

    // Read on first use: the list of rows is being made while this row is.
    private static class Words
    {
        internal static readonly IReadOnlyList<TriggerInstructionRow> Rows =
            [.. TriggerProduct.Instructions.Where(row => row is not MayPayRow and not InsteadIfRow)];
    }
}
