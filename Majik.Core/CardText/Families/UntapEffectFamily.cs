using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Untap the named source or the chosen permanents (CR 201.5, 400.7, 608.2b, 701.26b). Only a permanent
/// that becomes untapped gives an event. A stun counter replaces that change (CR 122.1d).</summary>
public sealed class UntapEffectFamily : INodeFamily<EffectDef.Untap>
{
    private const string Verb = "untap ";

    public string Id => "effect.untap";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.Untap);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115.1", "CR 122.1d", "CR 201.5", "CR 400.7", "CR 608.2b", "CR 701.26b"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985043",
        // The enclosing whole-line family's games prove it.
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Untap? Read(Phrase phrase, IGrammar grammar) =>
        ((Affected?)TapWords.Read(phrase, Verb, grammar) ?? (Affected?)TapWords.ReadSource(phrase, Verb, grammar)
            ?? (phrase.Text.StartsWith(Verb, StringComparison.OrdinalIgnoreCase)
                ? AffectedAttachedFamily.ReadForSource(grammar, phrase, phrase.Text[Verb.Length..]) : null)) is { } who
            ? new EffectDef.Untap(who) : null;

    public string Render(EffectDef.Untap node, IRenderer renderer) => node.Who is Affected.ThisObject or Affected.AttachedHost
        ? Verb + renderer.Render(NodeKind.Filter, node.Who) : TapWords.Write(node.Who, Verb, renderer);
}
