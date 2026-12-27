using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A private look, a cast bounded by the source's power, then the random bottom of the remaining objects
/// (CR 401.4, 608.2g–h, 701.20e).</summary>
internal sealed class AttackLookCastRow : TriggerInstructionRow
{
    private const string Start = "look at the top ";
    private const string Offer = " cards of your library. You may cast an instant or sorcery spell "
        + "with mana value less than or equal to ";
    private const string Tail = "'s power from among them without paying its mana cost. "
        + "Put the rest on the bottom of your library in a random order";
    private static readonly IReadOnlyList<string> Counts =
        ["two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    internal override string Id => "attack-look-cast";
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Source | TriggerOffer.SourcePermanent;
    internal override bool Records(EffectDef effect) => effect is EffectDef.LookAndCastBySourcePower;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.LookAndCastBySourcePower { Count: >= 2 and <= 10, Ceiling.PrintedReference.Length: > 0 };

    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Start, StringComparison.Ordinal) || !text.EndsWith(Tail, StringComparison.Ordinal))
            return null;
        var offer = text.IndexOf(Offer, Start.Length, StringComparison.Ordinal);
        if (offer < 0 || offer + Offer.Length >= text.Length - Tail.Length) return null;

        var count = text.AsSpan(Start.Length, offer - Start.Length);
        for (var i = 0; i < Counts.Count; i++)
        {
            if (!count.SequenceEqual(Counts[i])) continue;
            var self = text[(offer + Offer.Length)..^Tail.Length];
            return SelfReference.IsWholeReference(self, phrase.Card)
                ? new EffectDef.LookAndCastBySourcePower(i + 2, new QuantityDef.SourcePower(self))
                : null;
        }
        return null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.LookAndCastBySourcePower look && Matches(look)
            ? $"{Start}{Counts[look.Count - 2]}{Offer}{look.SelfWords}{Tail}"
            : null;
}
