using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

internal sealed class RevealToMatchSpellRow : SpellInstructionRow
{
    private const string Start = "reveal cards from the top of your library until you reveal a ";
    private const string Choose = "choose land or nonland. Reveal cards from the top of your library until you reveal a ";
    private const string AllToHand = Start + "nonland card, then put all cards revealed this way into your hand";
    private const string ChosenToHand = Choose + "card of the chosen kind. Put that card into your hand "
        + "and the rest on the bottom of your library in a random order";

    internal override string Id => "reveal-to-match";
    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Reveal cards from the top of your library until ", StringComparison.Ordinal)
        || paragraph.StartsWith("Choose land or nonland. Reveal cards ", StringComparison.Ordinal);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => words.Text switch
    {
        AllToHand => new EffectDef.RevealToMatch(RevealMatch.Nonland, RevealHitDestination.Hand, RevealRemainderDestination.Hand),
        ChosenToHand => new EffectDef.RevealToMatch(RevealMatch.ChosenKind, RevealHitDestination.Hand, RevealRemainderDestination.RandomBottom),
        _ => null,
    };

    internal override bool Accepts(SpellDef spell) => spell.Targets.Count == 0 && Render(spell) is not null;

    internal override string? Render(SpellDef spell)
    {
        if (spell.Effect is not EffectDef.RevealToMatch reveal) return null;
        return (reveal.Match, reveal.Hit, reveal.Remainder) switch
        {
            (RevealMatch.Nonland, RevealHitDestination.Hand, RevealRemainderDestination.Hand) => AllToHand,
            (RevealMatch.ChosenKind, RevealHitDestination.Hand, RevealRemainderDestination.RandomBottom) => ChosenToHand,
            _ => null,
        };
    }
}
