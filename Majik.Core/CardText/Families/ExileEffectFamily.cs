using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"exile target nonland permanent" (CR 406, 701.13a): the chosen targets are exiled together. A card in another
/// zone, a group without targets and "until ... leaves the battlefield" are other readings.</summary>
public sealed class ExileEffectFamily : INodeFamily<EffectDef.Exile>
{
    private const string Verb = "exile ";

    public string Id => "effect.exile";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Exile);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 406.1", "CR 608.2b", "CR 701.13a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348809445",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Exile? Read(Phrase phrase, IGrammar grammar)
    {
        var text = SliceInfo.Lower(phrase.Text);
        return text.StartsWith(Verb, StringComparison.Ordinal)
            && RemovalPhrase.Read(phrase, text[Verb.Length..], grammar) is { } who
            ? new EffectDef.Exile(who)
            : null;
    }

    public string Render(EffectDef.Exile node, IRenderer renderer) => Verb + RemovalPhrase.Write(node.Who, renderer).Text;
}
