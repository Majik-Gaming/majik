using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Untap target ..." (CR 115.1, CR 701.26b): the chosen permanents still legal as it resolves change together. Only a
/// permanent that changes gives an event.</summary>
public sealed class UntapEffectFamily : INodeFamily<EffectDef.Untap>
{
    private const string Verb = "untap ";

    public string Id => "effect.untap";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Untap);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 608.2b", "CR 701.26b"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985043",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Untap? Read(Phrase phrase, IGrammar grammar) =>
        TapWords.Read(phrase, Verb, grammar) is { } who ? new EffectDef.Untap(who) : null;

    public string Render(EffectDef.Untap node, IRenderer renderer) => TapWords.Write(node.Who, Verb, renderer);
}
