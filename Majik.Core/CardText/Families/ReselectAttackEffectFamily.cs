using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>Reselect the defender for one target, for each of up to a printed number of targets, or for each
/// attacking creature (CR 508.7). The choices are separate, and only the targeted forms announce targets (CR 603.3d).</summary>
public sealed class ReselectAttackEffectFamily : INodeFamily<EffectDef.ReselectAttack>
{
    private const string Head = "you may reselect which player or permanent ";
    private const string Tail = " is attacking";
    private const string Singular = "target attacking creature";
    private const string Choose = "choose ";
    private const string EachTarget = ". For each of them, ";
    private const string EachAttacker = "for each attacking creature, ";
    private const string Pronoun = Head + "that creature" + Tail;
    private const string All = EachAttacker + Pronoun;

    private static readonly Selector AttackingCreature =
        Selector.Permanents(ObjectFilter.Attacking & ObjectFilter.Is(CardType.Creature));
    private static readonly Affected.Each Attackers = new(AttackingCreature, distributive: true);

    public string Id => "effect.reselect-attack";
    public NodeKind Kind => NodeKind.Effect;
    public Type NodeType => typeof(EffectDef.ReselectAttack);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 508.7", "CR 508.7a", "CR 508.7b", "CR 508.7c", "CR 603.3d", "CR 608.2b"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349064535",
        Form = ProofForm.PerCardGames,
    };

    internal static bool MayRead(string text) => text == All
        || text.StartsWith(Head, StringComparison.Ordinal)
        || text.StartsWith(Choose, StringComparison.Ordinal)
            && text.EndsWith(EachTarget + Pronoun, StringComparison.Ordinal);

    internal static bool Matches(Affected who, IReadOnlyList<TargetSpec> targets) =>
        who == Attackers && targets.Count == 0
        || who is Affected.Target { Slot: 0, JoinedSource: null, NoEach: false } target
            && targets is [var slot] && IsAttackerSlot(slot, target.Distributive);

    private static bool IsAttackerSlot(TargetSpec slot, bool each) =>
        slot.Filter == AttackingCreature && slot.Rules == TargetRules.None
        && slot is { CountIsX: false, MaximumQuantity: null, SeatBinding: null }
        && (each ? slot is { Min: 0, Max: > 0 and < int.MaxValue } : slot is { Min: 1, Max: 1 });

    public EffectDef.ReselectAttack? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text;
        if (text == All) return new(Attackers);
        if (text == Head + Singular + Tail)
            return ReadTarget(phrase with { Text = Singular }, grammar, each: false);
        const string end = EachTarget + Pronoun;
        if (!text.StartsWith("choose up to ", StringComparison.Ordinal) || !text.EndsWith(end, StringComparison.Ordinal))
            return null;
        return ReadTarget(phrase with { Text = text[Choose.Length..^end.Length] }, grammar, each: true);
    }

    private static EffectDef.ReselectAttack? ReadTarget(Phrase phrase, IGrammar grammar, bool each) =>
        grammar.Read<TargetSpec>(NodeKind.Filter, phrase) is { } slot && IsAttackerSlot(slot, each)
            ? new(new Affected.Target(grammar.DeclareTarget(slot), Distributive: each)) : null;

    public string Render(EffectDef.ReselectAttack node, IRenderer renderer)
    {
        if (node.Who == Attackers) return All;
        if (node.Who is not Affected.Target target)
            throw new InvalidOperationException("The reselection effect has no proved wording.");
        return target.Distributive
            ? Choose + renderer.Render(NodeKind.Filter, renderer.Target(target.Slot)) + EachTarget + Pronoun
            : Head + renderer.Render(NodeKind.Filter, target) + Tail;
    }
}
