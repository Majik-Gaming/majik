using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Goad an announced creature or group, or give a creature pair a source-control duration (CR 701.15, 611.2b).</summary>
public sealed class TargetedGoadEffectFamily : INodeFamily<EffectDef.Goad>
{
    private const string Prefix = "goad ";
    internal const string Wording = Prefix + "target creature";
    private const string OptionalPrefix = Prefix + "up to ";
    private const string ChoosePair = "choose target creature an opponent controls. ";
    private const string TargetFirst = "That creature and ";
    private const string SourceFirst = " and that creature";
    private const string PairDuration = " are goaded ";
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
        if (phrase.Text == Prefix + "each creature target player controls")
            return new(new Affected.ControlledByTarget(ReadGroup("each creature you control"),
                grammar.DeclareTarget(TargetSpec.Player())), DurationDef.UntilYourNextTurn);
        Affected? who = phrase.Text switch
        {
            Wording => grammar.Read<Affected.Target>(NodeKind.Filter, phrase with { Text = "target creature" }),
            Prefix + NonYou => NonYouGroup,
            Prefix + Opponents => OpponentsGroup,
            _ when phrase.Text.StartsWith(OptionalPrefix, StringComparison.Ordinal) => ReadOptional(phrase, grammar),
            _ => null,
        };
        if (who is not null) return new(who, DurationDef.UntilYourNextTurn);
        return phrase.Text.StartsWith(ChoosePair, StringComparison.Ordinal) ? ReadPair(phrase, grammar) : null;
    }

    private static EffectDef.Goad? ReadPair(Phrase phrase, IGrammar grammar)
    {
        var pair = phrase.Text[ChoosePair.Length..];
        var split = pair.IndexOf(PairDuration, StringComparison.Ordinal);
        if (split < 0) return null;
        var subject = pair[..split];
        var sourceFirst = !subject.StartsWith(TargetFirst, StringComparison.Ordinal);
        var self = !sourceFirst ? subject[TargetFirst.Length..]
            : subject.EndsWith(SourceFirst, StringComparison.Ordinal) ? subject[..^SourceFirst.Length] : null;
        if (self is null || grammar.Read<Affected.ThisObject>(NodeKind.Filter, phrase with { Text = self }) is not { } source
            || grammar.Read<DurationDef.Conditional>(NodeKind.Duration,
                phrase with { Text = pair[(split + PairDuration.Length)..] }) is not
                { Conditions: [{ Object: DurationObject.Source, State: DurationState.ControlledByYou }] } duration
            || grammar.Read<TargetSpec>(NodeKind.Filter,
                phrase with { Text = "target creature an opponent controls" }) is not { } target) return null;
        return new(new Affected.Target(grammar.DeclareTarget(target), JoinedSource: source), duration)
            { SourceFirst = sourceFirst };
    }

    private static Affected.Target? ReadOptional(Phrase phrase, IGrammar grammar)
    {
        if (grammar.Read<TargetSpec>(NodeKind.Filter, phrase with { Text = phrase.Text[Prefix.Length..] }) is not { } target
            || !IsOptionalCreatureSlot(target)) return null;
        var several = target.Max > 1;
        return new Affected.Target(grammar.DeclareTarget(target), Distributive: several) { NoEach = several };
    }

    // Any creature, or one of another player (CR 109.5).
    private static readonly Selector[] Creatures =
    [
        TargetSpec.CreaturePermanent.Filter,
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.OpponentControls),
        Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.AnOpponentControls),
    ];

    internal static bool IsOptionalCreatureSlot(TargetSpec target) =>
        target is { Min: 0, CountIsX: false, SeatBinding: null }
        && Creatures.Contains(target.Filter) && target.Rules == TargetRules.None
        && target is { Max: >= 1 and <= 10, MaximumQuantity: null }
            or { Max: int.MaxValue, MaximumQuantity: QuantityDef.OpponentsAttackedThisTurn };

    public string Render(EffectDef.Goad node, IRenderer renderer)
    {
        if (node.IsConditionalPair && node.Who is Affected.Target { JoinedSource: { } source })
        {
            var self = renderer.Render(NodeKind.Filter, source);
            var subject = node.SourceFirst ? SliceInfo.Sentence(self) + SourceFirst : TargetFirst + self;
            return ChoosePair + subject + PairDuration + renderer.Render(NodeKind.Duration, node.Duration);
        }
        if (GroupWords(node) is { } group) return group;
        if (node.Duration == DurationDef.UntilYourNextTurn && node.Who is Affected.ControlledByTarget byPlayer
            && byPlayer.Group == ReadGroup("each creature you control") && renderer.Target(byPlayer.Slot) == TargetSpec.Player())
            return Prefix + "each creature target player controls";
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
