using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Choose an opponent at random. [This creature] attacks that player this combat if able." (CR 608.2d, 508.1d).
/// The two sentences are read together: "that player" has no meaning without the choice before it.</summary>
public sealed class ChooseRandomOpponentEffectFamily : INodeFamily<EffectDef.ChooseRandomOpponent>
{
    private const string Choice = "choose an opponent at random. ";
    private const string Attack = " attacks that player this combat if able";

    public string Id => "effect.choose-random-opponent";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.ChooseRandomOpponent);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 201.5", "CR 508.1d", "CR 511.2", "CR 608.2d", "CR 800.4a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350776408",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.ChooseRandomOpponent? Read(Phrase phrase, IGrammar grammar)
    {
        if (!phrase.Text.StartsWith(Choice, StringComparison.Ordinal)
            || !phrase.Text.EndsWith(Attack, StringComparison.Ordinal)
            || phrase.Text.Length <= Choice.Length + Attack.Length) return null;
        var self = phrase.Text[Choice.Length..^Attack.Length];
        return SelfReference.IsWholeReference(self, phrase.Card)
            ? new EffectDef.ChooseRandomOpponent(
                new EffectDef.AttackChosenPlayerThisCombat(new Affected.ThisObject(self)))
            : null;
    }

    public string Render(EffectDef.ChooseRandomOpponent node, IRenderer renderer) => node is
    {
        Among: null, Otherwise: null,
        Then: EffectDef.AttackChosenPlayerThisCombat { Who: Affected.ThisObject { PrintedReference: { } self } },
    }
        ? Choice + self + Attack
        : throw new InvalidOperationException($"{Id} does not write {node}.");
}
