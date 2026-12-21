using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Exile cards from the top of your library, with normal permission to play them this turn, through the end of
/// your next turn or until your next end step (CR 406, 611.2a, 305.2, 601.2). The cards stay in exile when permission
/// ends. The spelling is <see cref="ExileTopForPlayPhrase"/>.</summary>
public sealed class ExileTopForPlayFamily : INodeFamily<EffectDef.ExileTopForPlay>
{
    public string Id => "effect.exile-top-for-play";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.ExileTopForPlay);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 406", "CR 611.2a", "CR 305.2", "CR 601.2"],
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.ExileTopForPlay? Read(Phrase phrase, IGrammar grammar) => ExileTopForPlayPhrase.Read(phrase.Text);

    public string Render(EffectDef.ExileTopForPlay node, IRenderer renderer) => ExileTopForPlayPhrase.Print(node)
        ?? throw new InvalidOperationException($"{Id} does not write {node}.");
}
