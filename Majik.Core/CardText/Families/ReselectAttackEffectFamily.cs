using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You may reselect which player or permanent target attacking creature is attacking" (CR 508.7).</summary>
public sealed class ReselectAttackEffectFamily : INodeFamily<EffectDef.ReselectAttack>
{
    internal const string Prefix = "you may reselect which ";
    private const string Head = Prefix + "player or permanent ";
    private const string Tail = " is attacking";

    public string Id => "effect.reselect-attack";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.ReselectAttack);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 508.7", "CR 508.7a", "CR 508.7b", "CR 508.7c"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349064535",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.ReselectAttack? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Head, StringComparison.Ordinal) || !text.EndsWith(Tail, StringComparison.Ordinal)
            || text.Length <= Head.Length + Tail.Length) return null;
        var subject = phrase with { Text = text[Head.Length..^Tail.Length] };
        return grammar.Read<Affected.Target>(NodeKind.Filter, subject) is { } creature
            ? new EffectDef.ReselectAttack(creature) : null;
    }

    public string Render(EffectDef.ReselectAttack node, IRenderer renderer) =>
        Head + renderer.Render(NodeKind.Filter, node.Who) + Tail;
}
