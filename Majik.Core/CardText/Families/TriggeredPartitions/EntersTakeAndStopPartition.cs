using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"When [this] enters, choose target Human or artifact an opponent controls. For as long as [this] remains on the
/// battlefield, gain control of that permanent, it loses all abilities, and it can't attack or block." One instruction: the
/// three changes begin together, on the one target judged before the first of them, and end together (CR 603.6a, 603.3d,
/// 608.2b, 611.2b, 400.7).</summary>
internal sealed class EntersTakeAndStopPartition : TriggeredLinePartition
{
    internal const string Name = "enters-take-and-stop";

    private const string Choose = "choose ";
    private const string Then = ". ";
    private const string Changes = ", gain control of that permanent, it loses all abilities, and it can't attack or block";

    private static readonly DurationCondition SourceRemains = new(DurationObject.Source, DurationState.OnBattlefield);
    private static readonly TargetSpec HumanOrArtifact = TargetPhraseFamily.Describe(new TargetSpec(Selector.Permanents(
        (ObjectFilter.Is(CardSubtype.Human) | ObjectFilter.Is(CardType.Artifact)) & ObjectFilter.AnOpponentControls),
        1, 1, new TargetRules()));
    private static readonly Seq<CombatRestriction> Stopped =
        Seq.Of(CombatRestriction.CannotAttack, CombatRestriction.CannotBlock);

    internal override string Id => Name;
    internal override bool RequiresCreature => true;

    // Any instruction that takes a permanent and strips it at once is this shape: none of them falls to a broader proof.
    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.Together together
        && together.Changes.Any(change => change is EffectDef.GainControl);

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    private static EffectDef Instruction(DurationDef.Conditional lasts) => new EffectDef.Together(Seq.Of<EffectDef>(
        new EffectDef.GainControl(0) { Duration = lasts },
        new EffectDef.LoseAllAbilities(new Affected.Target(0), lasts),
        new EffectDef.RestrictCombat(new Affected.Target(0), Stopped, lasts)));

    private static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelf,
        Effect: EffectDef.Together { Changes: [EffectDef.GainControl { Duration: DurationDef.Conditional { Conditions: [var term], SourceWords: not null } lasts }, ..] },
        Targets: [var target],
        Optional: false, If: null, Word: null, RequiredAnchor: null, FunctionsIn: ZoneType.Battlefield,
    } && term == SourceRemains && target == HumanOrArtifact && frame.Effect == Instruction(lasts);

    internal static (TriggeredAbilityDef Node, IReadOnlyList<TargetSpec> Targets)? Read(
        Phrase phrase, Grammar.Session grammar, TriggerDef trigger, string? word, ConditionDef? condition)
    {
        var text = phrase.Text;
        if (!text.StartsWith(Choose, StringComparison.Ordinal) || !text.EndsWith(Changes, StringComparison.Ordinal))
            return null;
        var cut = text.IndexOf(Then, StringComparison.Ordinal);
        var end = text.Length - Changes.Length;
        if (cut < 0 || cut + Then.Length >= end
            || grammar.Read<TargetSpec>(NodeKind.Filter, new Phrase(text[Choose.Length..cut], phrase.Card)) is not { } target
            || grammar.Read<DurationDef.Conditional>(NodeKind.Duration,
                new Phrase(SliceInfo.Lower(text[(cut + Then.Length)..end]), phrase.Card)) is not { } lasts)
            return null;

        var frame = new TriggeredAbilityDef(trigger, Instruction(lasts), Seq.Of(target)) { Word = word, If = condition };
        return Matches(frame) ? (frame, [target]) : null;
    }

    internal static string? RenderBody(TriggeredAbilityDef frame, IRenderer renderer) => Matches(frame)
        ? Choose + renderer.Render(NodeKind.Filter, renderer.Target(0)) + Then
            + SliceInfo.Sentence(renderer.Render(NodeKind.Duration,
                ((EffectDef.GainControl)((EffectDef.Together)frame.Effect).Changes[0]).Duration!)) + Changes
        : null;
}
