using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Draw two cards, then discard a card.": the spell's controller draws, then chooses what to discard among the cards
/// then in their hand (CR 121.2, 608.2c, 701.9a).</summary>
internal sealed class DrawDiscardSpellRow : SpellInstructionRow
{
    private const string Before = "draw ";
    private const string Between = ", then discard ";

    internal override string Id => "draw-discard";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Draw ", StringComparison.Ordinal) && paragraph.Contains(Between, StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        var at = text.IndexOf(Between, StringComparison.Ordinal);
        return at >= Before.Length && text.StartsWith(Before, StringComparison.Ordinal)
            && CardCount.Read(text.AsSpan(Before.Length, at - Before.Length)) is { } drawn
            && CardCount.Read(text.AsSpan(at + Between.Length)) is { } discarded
                ? Of(drawn, discarded) : null;
    }

    private static EffectDef Of(int drawn, int discarded) => new EffectDef.Sequence(Seq.Of<EffectDef>(
        new EffectDef.Draw(new QuantityDef.Fixed(drawn)), new EffectDef.Discard(discarded)));

    private static (int Drawn, int Discarded)? Counts(SpellDef spell) =>
        spell is
        {
            Targets.Count: 0,
            Effect: EffectDef.Sequence { Steps: [EffectDef.Draw { Count: QuantityDef.Fixed drawn }, EffectDef.Discard discard] },
        } && spell.Effect == Of(drawn.Value, discard.Count) ? (drawn.Value, discard.Count) : null;

    internal override bool Accepts(SpellDef spell) =>
        Counts(spell) is var (drawn, discarded) && CardCount.Words(drawn) is not null && CardCount.Words(discarded) is not null;

    internal override string Render(SpellDef spell)
    {
        var (drawn, discarded) = Counts(spell)!.Value;
        return Before + CardCount.Words(drawn) + Between + CardCount.Words(discarded);
    }
}
