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

    internal override bool Records(EffectDef effect) => effect is EffectDef.MayPay;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.MayPay paid
        && (paid.Price is CostDef.Mana mana && ManaCostFamily.IsFixedCost(mana.Cost)
            || paid.Price is CostDef.TapPermanents { PowerCounts: false }
            || paid.Price is CostDef.Sacrifice sacrifice && ReadsSacrifice(sacrifice))
        && (paid.ChoosesX ? BoundXSteps.IsAttackPayment(paid.Then) : Inner(paid.Then) is not null);

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.MayPay { ChoosesX: true } ? targets.Count == 0
            : Inner(((EffectDef.MayPay)effect).Then)!.Takes(((EffectDef.MayPay)effect).Then, targets);

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.MayPay { ChoosesX: true } ? TriggerOffer.Source | TriggerOffer.Attack
            : Inner(((EffectDef.MayPay)effect).Then)!.Needs(((EffectDef.MayPay)effect).Then);

    internal static bool MayBindX(string body) => body.Contains("you may tap X ", StringComparison.Ordinal);

    internal static bool Binds(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.MayPay { ChoosesX: true } && WatchedEventPartition.Matches(frame);

    // A paid instruction needs its own source form to retain the exact triggering spell (CR 608.2h).
    private static TriggerInstructionRow? Inner(EffectDef then) =>
        then is EffectDef.MayPay or EffectDef.InsteadIf or EffectDef.Discover || then.CopiesTriggeringCast
            ? null : TriggerProduct.InstructionOf(then);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (ReadOffer(phrase, session) is not (var price, var rest)) return null;
        if (price is CostDef.TapPermanents { ChoosesX: true })
            return OrderedSteps.Read(rest, session, BoundXSteps.Payment) is { } bound && BoundXSteps.IsAttackPayment(bound)
                ? new EffectDef.MayPay(price, bound) : null;
        var then = TriggerProduct.ReadOwnWords(rest, session, Words.Rows)
            ?? session.Read<EffectDef>(NodeKind.Effect, rest)
            ?? session.Read<EffectDef>(NodeKind.Effect, rest with { Text = SliceInfo.Sentence(rest.Text) });
        return then is null || then.CopiesTriggeringCast ? null : new EffectDef.MayPay(price, then);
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
        if (words.StartsWith(Offer, StringComparison.Ordinal) || ReadCost(cost, phrase, grammar) is not { } price)
            return null;
        return (price, phrase with { Text = words });
    }

    internal static bool StartsOffer(string text) => text.StartsWith(Offer, StringComparison.Ordinal)
        && (text.AsSpan(Offer.Length).StartsWith(Pay, StringComparison.Ordinal)
            || text.AsSpan(Offer.Length).StartsWith(Tap, StringComparison.Ordinal)
            || text.AsSpan(Offer.Length).StartsWith(Sacrifice, StringComparison.Ordinal));

    private static CostDef? ReadCost(string cost, Phrase phrase, IGrammar grammar)
    {
        if (cost.StartsWith(Pay, StringComparison.Ordinal))
        {
            var mana = cost[Pay.Length..];
            return ManaCostFamily.IsFixedCost(mana) ? new CostDef.Mana(mana) : null;
        }

        var words = phrase with { Text = SliceInfo.Sentence(cost) };
        if (cost.StartsWith(Sacrifice, StringComparison.Ordinal))
            return grammar.Read<CostDef.Sacrifice>(NodeKind.Cost, words) is { } sacrifice && ReadsSacrifice(sacrifice)
                ? sacrifice : null;
        return TapPermanentsCostFamily.Read(words, resolving: true);
    }

    // This slice proves "another creature" and the choice between two simple nouns.
    internal static bool ReadsSacrifice(CostDef.Sacrifice cost) =>
        cost is { Count: 1, Group: null }
        && (cost.Noun == "another creature" || cost is { Filter: ObjectFilter.Or }
            && cost.Noun.Split(' ') is ["a" or "an", _, "or", _]);

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        var paid = (EffectDef.MayPay)effect;
        var then = paid.ChoosesX
            ? OrderedSteps.Render((EffectDef.Instructions)paid.Then, renderer, BoundXSteps.Payment)
            : TriggerProduct.RenderOwnWords(paid.Then, renderer) ?? renderer.Render(NodeKind.Effect, paid.Then);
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
