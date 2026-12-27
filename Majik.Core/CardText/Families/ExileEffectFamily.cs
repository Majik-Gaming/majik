using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"exile target nonland permanent" (CR 406, 701.13a): the chosen targets are exiled together. "exile all black
/// creatures" and "exile each ..." name a group without targets (<see cref="AffectedGroupFamily.ReadInstructionGroup"/>),
/// picked as the instruction is done (CR 608.2c, 608.2h). A card in another zone and "until ... leaves the battlefield"
/// are other readings.</summary>
public sealed class ExileEffectFamily : INodeFamily<EffectDef.Exile>
{
    private const string Verb = "exile ";

    public string Id => "effect.exile";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Exile);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 406.1", "CR 603.10a", "CR 608.2b", "CR 608.2c", "CR 701.13a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348809445",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Exile? Read(Phrase phrase, IGrammar grammar)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (!text.StartsWith(Verb, StringComparison.Ordinal)) return null;
        var words = text[Verb.Length..];
        Affected? who = RemovalPhrase.NamesAGroup(words)
            ? AffectedGroupFamily.ReadInstructionGroup(words, phrase.Card)
            : RemovalPhrase.Read(phrase, words, grammar, exactX: true);
        return who is null ? null : new EffectDef.Exile(who);
    }

    public string Render(EffectDef.Exile node, IRenderer renderer) =>
        Verb + (node.Who is Affected.Each group ? RemovalPhrase.WriteGroup(group) : RemovalPhrase.Write(node.Who, renderer).Text);
}
