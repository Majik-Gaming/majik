using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A turn change for the matched declaration cohort (CR 508.3, 611.2c).</summary>
internal sealed class DeclaredAttackersChangeRow : TurnChangeInstructionRow
{
    private const string They = "they";
    private const string Those = "those creatures";
    private const string Group = "creatures you control";

    internal override string Id => "declared-attackers-change";

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.AttackDeclaration | base.Needs(effect);

    protected override bool Holds(TurnChange change) => change is { Who: Affected.DeclaredAttackers, Amount: null };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var words = phrase.Text;
        var subject = words.StartsWith(They + " ", StringComparison.Ordinal) ? They
            : words.StartsWith(Those + " ", StringComparison.Ordinal) ? Those : null;
        return subject is not null && TurnChangeRows.Read(phrase with { Text = Group + words[subject.Length..] }, session)
            is { } change ? change.ChangeAbout(new Affected.DeclaredAttackers(subject == They)) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer)
    {
        if (TurnChangeRows.Of(effect)?.Who is not Affected.DeclaredAttackers cohort) return null;
        var group = new Affected.Each(Selector.Permanents(ObjectFilter.Is(Cards.Types.CardType.Creature) & ObjectFilter.YouControl));
        var text = renderer.Render(NodeKind.Effect, effect.ChangeAbout(group));
        return cohort.InstructionWords(renderer) + text[Group.Length..];
    }
}
