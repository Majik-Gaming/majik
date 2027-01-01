using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using RedrawDiscard = Majik.Core.Definitions.EffectDef.RedrawDiscard;
using StepJoin = Majik.Core.Definitions.EffectDef.StepJoin;

namespace Majik.Core.CardText.Families;

/// <summary>One wording reader for a whole-hand discard followed by a draw (CR 118.12, 121.2, 608.2c, 701.9a).
/// The draw can count the discards from this instruction or an independent quantity at resolution.</summary>
internal static class WholeHandRedrawPhrase
{
    internal const string Mandatory = "discard your hand";
    internal const string Optional = "you may discard your hand";
    private const string Draw = "draw ";
    private const string DamagedPlayer = "that player discards all the cards in their hand, then draws that many cards";
    private const string ForEachDiscarded = "draw a card for each card discarded this way";
    private const string EqualToDiscarded = "draw cards equal to the number of cards discarded this way";
    private const string Attacking = "draw cards equal to the number of attacking creatures";
    private const string TargetHand = "draw cards equal to the number of cards in target opponent's hand";

    private static readonly QuantityDef Attackers = new QuantityDef.InView(
        Quantity.Count(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Attacking)));

    private static readonly (RedrawDiscard Selection, StepJoin Join, string Words)[] Heads =
    [
        (RedrawDiscard.WholeHand, StepJoin.CommaThen, Mandatory + ", then "),
        (RedrawDiscard.WholeHand, StepJoin.And, Mandatory + " and "),
        (RedrawDiscard.WholeHand, StepJoin.SentenceThen, Mandatory + ". Then "),
        (RedrawDiscard.WholeHand, StepJoin.Sentence, Mandatory + ". "),
        (RedrawDiscard.OptionalWholeHand, StepJoin.CommaThen, Optional + ". If you do, "),
        (RedrawDiscard.OptionalWholeHandThen, StepJoin.CommaThen, Optional + ", then "),
        (RedrawDiscard.OptionalWholeHandThen, StepJoin.And, Optional + " and "),
    ];

    internal static bool Starts(string words) =>
        words.StartsWith(Mandatory, StringComparison.OrdinalIgnoreCase)
        || words.StartsWith(Optional, StringComparison.OrdinalIgnoreCase);

    internal static EffectDef.DiscardThenDrawThatMany? Read(Phrase phrase, IGrammar grammar)
    {
        if (phrase.Text == DamagedPlayer)
            return new(RedrawDiscard.WholeHand) { Who = new Drawers.TriggeringPlayer() };
        if (!Starts(phrase.Text)) return null;
        foreach (var (selection, join, head) in Heads)
        {
            if (!phrase.Text.StartsWith(head, StringComparison.OrdinalIgnoreCase)) continue;
            var words = phrase.Text[head.Length..];
            if (join == StepJoin.Sentence) words = SliceInfo.Lower(words);
            return ReadDraw(phrase, grammar, selection, join, words);
        }
        return null;
    }

    private static EffectDef.DiscardThenDrawThatMany? ReadDraw(Phrase phrase, IGrammar grammar,
        RedrawDiscard selection, StepJoin join, string words)
    {
        if (words is ForEachDiscarded or EqualToDiscarded)
            return new(selection, SaysEqual: words == EqualToDiscarded, Join: join);

        if (words == Attacking) return new(selection, Attackers, Join: join);
        if (words == TargetHand)
            return new(selection, new QuantityDef.TargetHandSize(grammar.DeclareTarget(TargetSpec.Opponent())), Join: join);
        if (!words.StartsWith(Draw, StringComparison.Ordinal)) return null;
        var amount = CardCount.Read(words.AsSpan(Draw.Length), extended: true) is { } fixedCount
            ? new QuantityDef.Fixed(fixedCount)
            : CountedSentence.Cards(phrase with { Text = words }, grammar);
        return amount is null ? null : new(selection, amount, Join: join);
    }

    internal static bool Matches(EffectDef effect) =>
        effect is EffectDef.DiscardThenDrawThatMany { Selection: not RedrawDiscard.AnyNumber };

    internal static bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.DiscardThenDrawThatMany { DrawCount: QuantityDef.TargetHandSize hand }
            ? hand.Slot == 0 && targets is [var target] && target == TargetSpec.Opponent()
            : targets.Count == 0;

    internal static string? Render(EffectDef.DiscardThenDrawThatMany effect, IRenderer renderer)
    {
        if (effect.Who is Drawers.TriggeringPlayer { Wording: EventPlayerWording.ThatPlayer })
            return effect is { Selection: RedrawDiscard.WholeHand, DrawCount: null, SaysEqual: false, Join: StepJoin.CommaThen }
                ? DamagedPlayer : null;
        if (effect.Who is not null) return null;
        foreach (var (selection, join, head) in Heads)
        {
            if (selection != effect.Selection || join != effect.Join) continue;
            if (RenderDraw(effect, renderer) is not { } draw) return null;
            return head + (join == StepJoin.Sentence ? SliceInfo.Sentence(draw) : draw);
        }
        return null;
    }

    private static string? RenderDraw(EffectDef.DiscardThenDrawThatMany effect, IRenderer renderer)
    {
        var amount = effect.DrawCount;
        if (amount is null) return effect.SaysEqual ? EqualToDiscarded : ForEachDiscarded;
        if (amount == Attackers) return Attacking;
        if (amount is QuantityDef.Fixed fixedCount && CardCount.Words(fixedCount.Value, extended: true) is { } cards)
            return Draw + cards;
        if (amount is QuantityDef.TargetHandSize target && renderer.Target(target.Slot) == TargetSpec.Opponent())
            return TargetHand;
        return CountQuantityFamily.IsCounted(amount) ? CountedSentence.PrintCards(amount, renderer) : null;
    }
}
