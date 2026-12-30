using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Take a card you own from outside the game or from face-up exile (CR 400.11b, 406.3, 608.2d).</summary>
public sealed class TakeFromOutsideTheGameEffectFamily : INodeFamily<EffectDef.TakeFromOutsideTheGame>
{
    public string Id => "effect.take-from-outside-the-game";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.TakeFromOutsideTheGame);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 400.11b", "CR 406.3", "CR 608.2d"],
        Form = ProofForm.PerCardGames,
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=361693170",
    };

    public string Render(EffectDef.TakeFromOutsideTheGame node, IRenderer renderer) =>
        Print(node) ?? throw new InvalidOperationException("The wish has no printed form.");

    private const string Reveal = "you may reveal ";
    private const string AndPut = " card you own from outside the game and put it into your hand";
    private const string PutAny = "you may put a card you own from outside the game into your hand";
    private const string OrChoose = " card you own from outside the game or choose a face-up ";
    private const string InExile = " card you own in exile. Put that card into your hand";

    public EffectDef.TakeFromOutsideTheGame? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text;
        if (text == PutAny) return new EffectDef.TakeFromOutsideTheGame(null, Optional: true, Reveals: false);
        if (!text.StartsWith(Reveal, StringComparison.Ordinal)) return null;
        if (text.EndsWith(AndPut, StringComparison.Ordinal))
            return CardKindPhrase.Read(text[Reveal.Length..^AndPut.Length]) is { } kind
                ? new EffectDef.TakeFromOutsideTheGame(kind, Optional: true, Reveals: true) : null;

        var or = text.IndexOf(OrChoose, StringComparison.Ordinal);
        if (or < Reveal.Length || or + OrChoose.Length >= text.Length - InExile.Length
            || !text.EndsWith(InExile, StringComparison.Ordinal)
            || CardKindPhrase.Read(text[Reveal.Length..or]) is not { } either) return null;
        // "an Eldrazi" outside the game and "face-up Eldrazi" in exile are one quality.
        var quality = CardKindPhrase.Print(either);
        return text[(or + OrChoose.Length)..^InExile.Length] == quality[(quality.IndexOf(' ') + 1)..]
            ? new EffectDef.TakeFromOutsideTheGame(either, Optional: true, Reveals: true, OrFaceUpExile: true) : null;
    }

    internal static string? Print(EffectDef.TakeFromOutsideTheGame take)
    {
        if (!take.Optional)
            return null;
        if (take.Quality is null) return take is { Reveals: false, OrFaceUpExile: false } ? PutAny : null;
        if (!take.Reveals) return null;
        var quality = CardKindPhrase.Print(take.Quality);
        return take.OrFaceUpExile
            ? Reveal + quality + OrChoose + quality[(quality.IndexOf(' ') + 1)..] + InExile
            : Reveal + quality + AndPut;
    }
}
