using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever this creature attacks" and its qualification for controlling no other permanent of a creature
/// subtype, or for controlling another creature with an attached subtype. These qualifications examine the declaration
/// (CR 508.3a, 508.4, 603.2).</summary>
public sealed class AttacksSelfTriggerFamily() : SelfTriggerFamily<TriggerDef.AttacksSelf>(
    "trigger.attacks-self", "Whenever ", "attacks", self => new(self), node => node.PrintedReference,
    "CR 603.1", "CR 508.3a", "CR 508.4")
{
    private const string Qualification = " while you don't control ";
    private const string AttachedQualification = " while you control ";

    public override TriggerDef.AttacksSelf? Read(Phrase phrase, IGrammar grammar)
    {
        if (ReadSelf(phrase, "When ", " attacks") is { } self) return new(self) { SaysWhen = true };
        if (base.Read(phrase, grammar) is { } ordinary) return ordinary;
        var attachmentAt = phrase.Text.IndexOf(AttachedQualification, StringComparison.Ordinal);
        if (attachmentAt >= 0)
        {
            var words = phrase.Text[(attachmentAt + AttachedQualification.Length)..];
            return CountNoun.ReadAnotherBearer(words) is { } bearer
                && base.Read(phrase with { Text = phrase.Text[..attachmentAt] }, grammar) is { } qualified
                    ? qualified with { While = new ConditionDef.YouControl(bearer) } : null;
        }

        var at = phrase.Text.IndexOf(Qualification, StringComparison.Ordinal);
        if (at < 0) return null;
        if (base.Read(phrase with { Text = phrase.Text[..at] }, grammar) is not { } attack
            || grammar.Read<ObjectFilter>(NodeKind.Filter, phrase with { Text = phrase.Text[(at + Qualification.Length)..] })
                is not { } filter) return null;

        var condition = new ConditionDef.YouControlNone(filter);
        return IsNegativeOtherSubtype(condition) ? attack with { While = condition } : null;
    }

    internal static bool IsNegativeOtherSubtype(ConditionDef? condition) =>
        condition is ConditionDef.YouControlNone
        {
            Filter: ObjectFilter.And(ObjectFilter.HasCardSubtype(var subtype), ObjectFilter.NotTheSource),
        } && CreatureTypes.IsCreatureType(subtype);

    public override string Render(TriggerDef.AttacksSelf node, IRenderer renderer)
    {
        if (node.While is null)
        {
            var printed = base.Render(node, renderer);
            return node.SaysWhen ? "When " + printed["Whenever ".Length..] : printed;
        }
        if (node.While is ConditionDef.YouControl { ArticleEach: false } control
            && CountNoun.PrintAnotherBearer(control.Filter) is { } bearer)
            return base.Render(node, renderer) + AttachedQualification + bearer;
        if (node.While is not ConditionDef.YouControlNone condition || !IsNegativeOtherSubtype(condition))
            throw new InvalidOperationException("The attack qualification has no supported printed wording.");
        return base.Render(node, renderer) + Qualification + renderer.Render(NodeKind.Filter, condition.Filter);
    }
}
