using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "You may pay {mana} / tap N untapped permanents. If you do, [instruction]" (CR 118.12): the payment in front of any instruction of another row. The
/// instruction's targets are chosen as the ability is put on the stack (CR 603.3d) and it asks of the event what it asks
/// alone. The cost is fixed. "When you do" is a reflexive trigger (CR 603.12).
/// </summary>
internal sealed class MayPayRow : TriggerInstructionRow
{
    private const string Offer = "you may ";
    private const string Pay = "pay ";
    private const string Tap = "tap ";
    private const string IfYouDo = ". If you do, ";

    internal override string Id => "may-pay";

    internal override bool SaysItsOwnMay => true;

    internal override bool Records(EffectDef effect) => effect is EffectDef.MayPay;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.MayPay paid
        && (paid.Price is CostDef.Mana mana && ManaCostFamily.IsFixedCost(mana.Cost)
            || paid.Price is CostDef.TapPermanents { PowerCounts: false })
        && Inner(paid.Then) is not null;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        Inner(((EffectDef.MayPay)effect).Then)!.Takes(((EffectDef.MayPay)effect).Then, targets);

    internal override TriggerOffer Needs(EffectDef effect) =>
        Inner(((EffectDef.MayPay)effect).Then)!.Needs(((EffectDef.MayPay)effect).Then);

    // The row of the instruction paid for; one payment is never in front of another, or of a choice of instructions.
    private static TriggerInstructionRow? Inner(EffectDef then) =>
        then is EffectDef.MayPay or EffectDef.InsteadIf ? null : TriggerProduct.InstructionOf(then);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (!StartsOffer(text)) return null;
        var at = text.IndexOf(IfYouDo, StringComparison.Ordinal);
        if (at <= Offer.Length)
            return null;
        var cost = text[Offer.Length..at];
        var words = text[(at + IfYouDo.Length)..];
        if (words.StartsWith(Offer, StringComparison.Ordinal) || ReadCost(cost, phrase, session) is not { } price)
            return null;
        var rest = phrase with { Text = words };
        var then = TriggerProduct.ReadOwnWords(rest, session, Words.Rows)
            ?? session.Read<EffectDef>(NodeKind.Effect, rest)
            ?? session.Read<EffectDef>(NodeKind.Effect, rest with { Text = SliceInfo.Sentence(words) });
        return then is null ? null : new EffectDef.MayPay(price, then);
    }

    internal static bool StartsOffer(string text) => text.StartsWith(Offer, StringComparison.Ordinal)
        && (text.AsSpan(Offer.Length).StartsWith(Pay, StringComparison.Ordinal)
            || text.AsSpan(Offer.Length).StartsWith(Tap, StringComparison.Ordinal));

    private static CostDef? ReadCost(string cost, Phrase phrase, Grammar.Session session)
    {
        if (cost.StartsWith(Pay, StringComparison.Ordinal))
        {
            var mana = cost[Pay.Length..];
            return ManaCostFamily.IsFixedCost(mana) ? new CostDef.Mana(mana) : null;
        }

        return session.Read<CostDef.TapPermanents>(NodeKind.Cost, phrase with { Text = SliceInfo.Sentence(cost) });
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        var paid = (EffectDef.MayPay)effect;
        var then = TriggerProduct.RenderOwnWords(paid.Then, renderer) ?? renderer.Render(NodeKind.Effect, paid.Then);
        // A family that reads a sentence of its own prints it capitalised; here it is the middle of one.
        if (then.StartsWith("Regenerate ", StringComparison.Ordinal)) then = SliceInfo.Lower(then);
        var cost = renderer.Render(NodeKind.Cost, paid.Price);
        return Offer + (paid.Price is CostDef.Mana ? Pay + cost : SliceInfo.Lower(cost)) + IfYouDo + then;
    }

    // Read on first use: the list of rows is being made while this row is.
    private static class Words
    {
        internal static readonly IReadOnlyList<TriggerInstructionRow> Rows =
            [.. TriggerProduct.Instructions.Where(row => row is not MayPayRow and not InsteadIfRow)];
    }
}
