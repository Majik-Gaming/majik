using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Look at the top cards of your library, keep at most one of them on top and exile the rest
/// (CR 608.2c, 701.20e).</summary>
public sealed class LookKeepOnTopEffectFamily : INodeFamily<EffectDef.LookAndDistribute>
{
    public string Id => "effect.look-keep-on-top";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.LookAndDistribute);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 401.2", "CR 608.2c", "CR 701.20e"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=361693457",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.LookAndDistribute? Read(Phrase phrase, IGrammar grammar) =>
        TopOrderPhrase.ReadKeepExile(phrase.Text);

    public string Render(EffectDef.LookAndDistribute node, IRenderer renderer) =>
        TopOrderPhrase.PrintKeepExile(node)
            ?? throw new InvalidOperationException($"{Id} does not print this look.");
}
