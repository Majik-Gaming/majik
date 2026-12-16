using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The permission for one object to attack as though it lacked defender for the rest of this turn.</summary>
public sealed class AttackPermissionEffectFamily : INodeFamily<EffectDef.AttackAsThoughNoDefender>
{
    internal const string Words = "can attack this turn as though it didn't have defender";

    public string Id => "effect.attack-as-though-no-defender";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.AttackAsThoughNoDefender);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 702.3b", "CR 508.1c", "CR 611.2a", "CR 514.2", "CR 400.7", "CR 608.2b"],
        Item = "Majik-Gaming/majik#6283",
        Form = ProofForm.PerCardGames,
    };

    internal static bool IsSingular(Affected who) =>
        who is Affected.ThisObject or Affected.Target { Distributive: false, JoinedSource: null };

    public EffectDef.AttackAsThoughNoDefender? Read(Phrase phrase, IGrammar grammar)
    {
        const string suffix = " " + Words;
        if (!phrase.Text.EndsWith(suffix, StringComparison.Ordinal)) return null;
        return EffectPhrases.Subject(grammar, phrase, phrase.Text[..^suffix.Length]) is { } who && IsSingular(who)
            ? new EffectDef.AttackAsThoughNoDefender(who) : null;
    }

    public string Render(EffectDef.AttackAsThoughNoDefender node, IRenderer renderer) => IsSingular(node.Who)
        ? $"{renderer.Render(NodeKind.Filter, node.Who)} {Words}"
        : throw new InvalidOperationException("The printed permission names the source or one target.");
}
