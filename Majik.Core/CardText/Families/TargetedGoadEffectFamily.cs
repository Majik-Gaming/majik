using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A creature target or a group of creatures, goaded until the resolving controller's next turn (CR 701.15).</summary>
public sealed class TargetedGoadEffectFamily : INodeFamily<EffectDef.Goad>
{
    private const string Prefix = "goad ";
    internal const string Wording = Prefix + "target creature";
    private const string NonYou = "all creatures you don't control";
    private const string Opponents = "all creatures your opponents control";

    private static readonly Affected.Each NonYouGroup = ReadGroup(NonYou);
    private static readonly Affected.Each OpponentsGroup = ReadGroup(Opponents);

    private static Affected.Each ReadGroup(string words) =>
        AffectedGroupFamily.ReadSweepGroup(words, distinguishOpponents: true)
        ?? throw new InvalidOperationException($"The group '{words}' is not read.");

    public string Id => "effect.targeted-goad";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.Goad);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 115", "CR 603.3d", "CR 608.2b", "CR 701.15"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349771497",
        Form = ProofForm.PerCardGames,
    };

    public EffectDef.Goad? Read(Phrase phrase, IGrammar grammar)
    {
        Affected? who = phrase.Text switch
        {
            Wording => grammar.Read<Affected.Target>(NodeKind.Filter, phrase with { Text = "target creature" }),
            Prefix + NonYou => NonYouGroup,
            Prefix + Opponents => OpponentsGroup,
            _ => null,
        };
        return who is null ? null : new(who, DurationDef.UntilYourNextTurn);
    }

    public string Render(EffectDef.Goad node, IRenderer renderer) =>
        GroupWords(node) ?? (node.Duration == DurationDef.UntilYourNextTurn && node.Who is Affected.Target target
            && renderer.Render(NodeKind.Filter, target) == "target creature"
            ? Wording
            : throw new InvalidOperationException("The goad effect has no proved wording."));

    internal static string? GroupWords(EffectDef.Goad node)
    {
        if (node.Duration != DurationDef.UntilYourNextTurn) return null;
        if (node.Who == NonYouGroup) return Prefix + NonYou;
        return node.Who == OpponentsGroup ? Prefix + Opponents : null;
    }
}
