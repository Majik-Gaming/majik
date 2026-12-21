using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>One mandatory creature target, goaded until the resolving controller's next turn (CR 701.15).</summary>
public sealed class TargetedGoadEffectFamily : INodeFamily<EffectDef.Goad>
{
    private const string Prefix = "goad ";
    internal const string Wording = Prefix + "target creature";

    public string Id => "effect.targeted-goad";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.Goad);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115", "CR 603.3d", "CR 608.2b", "CR 701.15"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349771497",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Goad? Read(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Wording &&
        grammar.Read<Affected.Target>(NodeKind.Filter, phrase with { Text = phrase.Text[Prefix.Length..] }) is { } target
            ? new(target, DurationDef.UntilYourNextTurn)
            : null;

    public string Render(EffectDef.Goad node, IRenderer renderer) =>
        node.Duration == DurationDef.UntilYourNextTurn
            && renderer.Render(NodeKind.Filter, node.Who) == "target creature"
            ? Wording
            : throw new InvalidOperationException("Only goad of one unrestricted creature until your next turn is read.");
}
