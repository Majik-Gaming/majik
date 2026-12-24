using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Tap target ..." (CR 115.1, CR 701.26a): the chosen permanents still legal as it resolves change together. Only a
/// permanent that changes gives an event.</summary>
public sealed class TapEffectFamily : INodeFamily<EffectDef.Tap>
{
    private const string Verb = "tap ";

    public string Id => "effect.tap";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Tap);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 608.2b", "CR 701.26a"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985043",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Tap? Read(Phrase phrase, IGrammar grammar) =>
        TapWords.Read(phrase, Verb, grammar) is { } who ? new EffectDef.Tap(who) : null;

    public string Render(EffectDef.Tap node, IRenderer renderer) => TapWords.Write(node.Who, Verb, renderer);
}
