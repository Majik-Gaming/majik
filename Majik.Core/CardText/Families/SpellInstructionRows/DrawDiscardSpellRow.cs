using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Draw two cards, then discard a card." and "Draw X cards, then discard a card.": the spell's controller draws,
/// then chooses what to discard among the cards then in their hand (CR 107.3a, 121.2, 608.2c, 701.9a).</summary>
internal sealed class DrawDiscardSpellRow : SpellInstructionRow
{
    private const string Before = "draw ";
    private const string Between = ", then discard ";
    private const string AnnouncedX = "X cards";

    internal override string Id => "draw-discard";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Draw ", StringComparison.Ordinal) && paragraph.Contains(Between, StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        var at = text.IndexOf(Between, StringComparison.Ordinal);
        if (at < Before.Length || !text.StartsWith(Before, StringComparison.Ordinal)) return null;
        var cards = text.AsSpan(Before.Length, at - Before.Length);
        QuantityDef? drawn = cards is AnnouncedX ? QuantityDef.AnnouncedX
            : CardCount.Read(cards) is { } printed ? new QuantityDef.Fixed(printed) : null;
        return drawn is not null && CardCount.Read(text.AsSpan(at + Between.Length)) is { } discarded
            ? Of(drawn, discarded) : null;
    }

    private static EffectDef Of(QuantityDef drawn, int discarded) => new EffectDef.Sequence(Seq.Of<EffectDef>(
        new EffectDef.Draw(drawn), new EffectDef.Discard(discarded)));

    // The words of the number drawn, or null when a number has none.
    private static string? Drawn(QuantityDef count) =>
        count == QuantityDef.AnnouncedX ? AnnouncedX
        : count is QuantityDef.Fixed fixedCount ? CardCount.Words(fixedCount.Value) : null;

    private static (QuantityDef Drawn, int Discarded)? Counts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.Sequence { Steps: [EffectDef.Draw draw, EffectDef.Discard discard] } }
            && spell.Effect == Of(draw.Count, discard.Count) ? (draw.Count, discard.Count) : null;

    internal override bool Accepts(SpellDef spell) =>
        Counts(spell) is var (drawn, discarded) && Drawn(drawn) is not null && CardCount.Words(discarded) is not null;

    internal override string Render(SpellDef spell)
    {
        var (drawn, discarded) = Counts(spell)!.Value;
        return Before + Drawn(drawn) + Between + CardCount.Words(discarded);
    }
}
