using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "Discard any number of cards, then draw that many cards" in a sentence of an ability (CR 608.2c, 701.9a): the
/// ability's controller chooses the discards, and draws as many as were really discarded. The whole-hand wording
/// delegates to the same reader used by the spell, triggered and activated carriers.
/// </summary>
public sealed class DiscardThenDrawThatManyEffectFamily : INodeFamily<EffectDef.DiscardThenDrawThatMany>
{
    private const string Printed = "discard any number of cards, then draw that many cards";

    public string Id => "effect.discard-then-draw-that-many";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.DiscardThenDrawThatMany);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 121.2", "CR 608.2c", "CR 614.6", "CR 701.9a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348736817",
        // The enclosing whole-line family's games prove the effect in its place.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.DiscardThenDrawThatMany? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Printed ? new EffectDef.DiscardThenDrawThatMany() : WholeHandRedrawPhrase.Read(phrase, grammar);

    public string Render(EffectDef.DiscardThenDrawThatMany node, IRenderer renderer) =>
        node.Selection == EffectDef.RedrawDiscard.AnyNumber ? Printed
            : WholeHandRedrawPhrase.Render(node, renderer) ?? throw new InvalidOperationException("The redraw has no printed wording.");
}
