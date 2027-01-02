using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.5, 608.2b–d, 701.26. The target is required, and the change is chosen on resolution.</summary>
public sealed class TapOrUntapEffectFamily : INodeFamily<EffectDef.TapOrUntap>
{
    internal const string Verb = "you may tap or untap ";

    public string Id => "effect.tap-or-untap";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.TapOrUntap);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 603.5", "CR 608.2b", "CR 608.2d", "CR 701.26"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985043",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.TapOrUntap? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text.StartsWith(Verb, StringComparison.OrdinalIgnoreCase)
        && (phrase.Text.AsSpan(Verb.Length).StartsWith("target ", StringComparison.OrdinalIgnoreCase)
            || phrase.Text.AsSpan(Verb.Length).StartsWith("another target ", StringComparison.OrdinalIgnoreCase))
        && TapWords.Read(phrase, Verb, grammar) is { Distributive: false, JoinedSource: null } who
            ? new EffectDef.TapOrUntap(who) : null;

    public string Render(EffectDef.TapOrUntap node, IRenderer renderer) => TapWords.Write(node.Who, Verb, renderer);
}
