using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One wording reader for a whole-hand discard followed by a draw (CR 118.12, 121.2, 608.2c, 701.9a).
/// The draw can count the discards from this instruction or an independent quantity at resolution.</summary>
internal static class WholeHandRedrawPhrase
{
    internal const string Mandatory = "discard your hand";
    internal const string Optional = "you may discard your hand";
    private const string Then = ", then ";
    private const string IfYouDo = ". If you do, ";
    private const string Draw = "draw ";
    private const string ForEachDiscarded = "draw a card for each card discarded this way";
    private const string EqualToDiscarded = "draw cards equal to the number of cards discarded this way";
    private const string Attacking = "draw cards equal to the number of attacking creatures";
    private const string TargetHand = "draw cards equal to the number of cards in target opponent's hand";

    private static readonly QuantityDef Attackers = new QuantityDef.InView(
        Quantity.Count(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.Attacking)));

    internal static bool Starts(string words) =>
        words.StartsWith(Mandatory, StringComparison.OrdinalIgnoreCase)
        || words.StartsWith(Optional, StringComparison.OrdinalIgnoreCase);

    internal static EffectDef.DiscardThenDrawThatMany? Read(Phrase phrase, IGrammar grammar)
    {
        var optional = phrase.Text.StartsWith(Optional, StringComparison.OrdinalIgnoreCase);
        var head = optional ? Optional + IfYouDo : Mandatory + Then;
        if (!phrase.Text.StartsWith(head, StringComparison.OrdinalIgnoreCase)) return null;

        var discard = optional ? EffectDef.RedrawDiscard.OptionalWholeHand : EffectDef.RedrawDiscard.WholeHand;
        var words = phrase.Text[head.Length..];
        if (words is ForEachDiscarded or EqualToDiscarded)
            return new(discard, SaysEqual: words == EqualToDiscarded);

        if (words == Attacking) return new(discard, Attackers);
        if (words == TargetHand)
            return new(discard, new QuantityDef.TargetHandSize(grammar.DeclareTarget(TargetSpec.Opponent())));
        if (!words.StartsWith(Draw, StringComparison.Ordinal)) return null;
        var amount = CardCount.Read(words.AsSpan(Draw.Length)) is { } fixedCount
            ? new QuantityDef.Fixed(fixedCount)
            : CountedSentence.Cards(phrase with { Text = words }, grammar);
        return amount is null ? null : new(discard, amount);
    }

    internal static bool Matches(EffectDef effect) =>
        effect is EffectDef.DiscardThenDrawThatMany { Selection: not EffectDef.RedrawDiscard.AnyNumber };

    internal static bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.DiscardThenDrawThatMany { DrawCount: QuantityDef.TargetHandSize { Slot: 0 } }
            ? targets is [var target] && target == TargetSpec.Opponent()
            : targets.Count == 0;

    internal static string? Render(EffectDef.DiscardThenDrawThatMany effect, IRenderer renderer)
    {
        if (!Matches(effect)) return null;
        var head = effect.Selection == EffectDef.RedrawDiscard.OptionalWholeHand ? Optional + IfYouDo : Mandatory + Then;
        var amount = effect.DrawCount;
        if (amount is null) return head + (effect.SaysEqual ? EqualToDiscarded : ForEachDiscarded);
        if (amount == Attackers) return head + Attacking;
        if (amount is QuantityDef.Fixed fixedCount && CardCount.Words(fixedCount.Value) is { } cards)
            return head + Draw + cards;
        if (amount is QuantityDef.TargetHandSize target && renderer.Target(target.Slot) == TargetSpec.Opponent())
            return head + TargetHand;
        var draw = CountQuantityFamily.IsCounted(amount) ? CountedSentence.PrintCards(amount, renderer) : null;
        return draw is null ? null : head + draw;
    }
}
