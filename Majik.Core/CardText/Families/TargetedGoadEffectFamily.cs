using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A creature target or a group of creatures, goaded until the resolving controller's next turn (CR 701.15).</summary>
public sealed class TargetedGoadEffectFamily : INodeFamily<EffectDef.Goad>
{
    private const string Prefix = "goad ";
    internal const string Wording = Prefix + "target creature";
    private const string OptionalPrefix = Prefix + "up to ";
    private const string NonYou = "all creatures you don't control";
    private const string Opponents = "all creatures your opponents control";

    private static readonly Affected.Each NonYouGroup = ReadGroup(NonYou);
    private static readonly Affected.Each OpponentsGroup = ReadGroup(Opponents);

    private static Affected.Each ReadGroup(string words) =>
        AffectedGroupFamily.ReadSweepGroup(words)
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
            _ when phrase.Text.StartsWith(OptionalPrefix, StringComparison.Ordinal) => ReadOptional(phrase, grammar),
            _ => null,
        };
        return who is null ? null : new(who, DurationDef.UntilYourNextTurn);
    }

    private static Affected.Target? ReadOptional(Phrase phrase, IGrammar grammar)
    {
        if (grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = phrase.Text[Prefix.Length..] }) is not { } target
            || !IsOptionalCreatureSlot(target)) return null;
        var several = target.Max > 1;
        return new Affected.Target(grammar.DeclareTarget(target), Distributive: several) { NoEach = several };
    }

    internal static bool IsOptionalCreatureSlot(TargetSpec target) =>
        target is { Min: 0, CountIsX: false, SeatBinding: null }
        && target.Filter == TargetSpec.CreaturePermanent.Filter && target.Rules == TargetRules.None
        && target is { Max: >= 1 and <= 10, MaximumQuantity: null }
            or { Max: int.MaxValue, MaximumQuantity: QuantityDef.OpponentsAttackedThisTurn };

    public string Render(EffectDef.Goad node, IRenderer renderer)
    {
        if (GroupWords(node) is { } group) return group;
        if (node.Duration == DurationDef.UntilYourNextTurn
            && node.Who is Affected.Target { JoinedSource: null } target)
        {
            var words = renderer.Render(NodeKind.Filter, target);
            if (words == "target creature" || IsOptionalCreatureSlot(renderer.Target(target.Slot))
                && target.Distributive == (renderer.Target(target.Slot).Max > 1) && target.NoEach == target.Distributive)
                return Prefix + words;
        }
        throw new InvalidOperationException("The goad effect has no proved wording.");
    }

    internal static string? GroupWords(EffectDef.Goad node)
    {
        if (node.Duration != DurationDef.UntilYourNextTurn) return null;
        if (node.Who == NonYouGroup) return Prefix + NonYou;
        return node.Who == OpponentsGroup ? Prefix + Opponents : null;
    }
}
