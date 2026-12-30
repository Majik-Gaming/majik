using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Take a card you own from outside the game, as a spell or a step of one (CR 400.11b, 608.2d).</summary>
internal sealed class TakeFromOutsideTheGameSpellRow : SpellInstructionRow
{
    private const string Reveal = "you may reveal ";
    private const string AndPut = " card you own from outside the game and put it into your hand";
    private const string PutAny = "you may put a card you own from outside the game into your hand";
    private const string OrChoose = " card you own from outside the game or choose a face-up ";
    private const string InExile = " card you own in exile. Put that card into your hand";

    internal override string Id => "take-from-outside-the-game";

    internal override bool JoinsSteps => true;

    internal override bool Candidate(string paragraph) =>
        paragraph.Contains("outside the game", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        if (text == PutAny) return new EffectDef.TakeFromOutsideTheGame(null, Optional: true, Reveals: false);
        if (!text.StartsWith(Reveal, StringComparison.Ordinal)) return null;
        if (text.EndsWith(AndPut, StringComparison.Ordinal))
            return CardKindPhrase.Read(text[Reveal.Length..^AndPut.Length]) is { } kind
                ? new EffectDef.TakeFromOutsideTheGame(kind, Optional: true, Reveals: true) : null;

        var or = text.IndexOf(OrChoose, StringComparison.Ordinal);
        if (or < 0 || !text.EndsWith(InExile, StringComparison.Ordinal)
            || CardKindPhrase.Read(text[Reveal.Length..or]) is not { } either) return null;
        // "an Eldrazi" outside the game and "face-up Eldrazi" in exile are one quality.
        var quality = CardKindPhrase.Print(either);
        return text[(or + OrChoose.Length)..^InExile.Length] == quality[(quality.IndexOf(' ') + 1)..]
            ? new EffectDef.TakeFromOutsideTheGame(either, Optional: true, Reveals: true, OrFaceUpExile: true) : null;
    }

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell)
    {
        if (spell is not { Targets.Count: 0, Effect: EffectDef.TakeFromOutsideTheGame { Optional: true } take })
            return null;
        if (take.Quality is null) return take is { Reveals: false, OrFaceUpExile: false } ? PutAny : null;
        if (!take.Reveals) return null;
        var quality = CardKindPhrase.Print(take.Quality);
        return take.OrFaceUpExile
            ? Reveal + quality + OrChoose + quality[(quality.IndexOf(' ') + 1)..] + InExile
            : Reveal + quality + AndPut;
    }
}
