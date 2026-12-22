using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Creature spells you cast this turn can't be countered" and the same of another spell card type
/// (CR 101.2, 611.2a, 514.2).</summary>
public sealed class UncounterableCastsEffectFamily : INodeFamily<EffectDef.SpellsYouCastCannotBeCounteredThisTurn>
{
    private const string Tail = " spells you cast this turn can't be countered";

    public string Id => "effect.uncounterable-casts";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.SpellsYouCastCannotBeCounteredThisTurn);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 101.2", "CR 514.2", "CR 611.2a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350773634",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.SpellsYouCastCannotBeCounteredThisTurn? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.EndsWith(Tail, StringComparison.Ordinal)) return null;
        var word = SliceInfo.Sentence(phrase.Text[..^Tail.Length]);
        // A land is never a spell (CR 305.9).
        return Enum.TryParse(word, out CardType type) && type.ToString() == word && type != CardType.Land
            ? new EffectDef.SpellsYouCastCannotBeCounteredThisTurn(type)
            : null;
    }

    public string Render(EffectDef.SpellsYouCastCannotBeCounteredThisTurn node, IRenderer renderer) =>
        SliceInfo.Lower(node.Type.ToString()) + Tail;
}
