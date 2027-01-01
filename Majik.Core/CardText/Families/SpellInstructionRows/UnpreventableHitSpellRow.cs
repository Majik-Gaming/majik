using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 615.12. The prohibition belongs to the damage of this instruction alone.</summary>
internal sealed class UnpreventableHitSpellRow : SpellInstructionRow
{
    internal const string Separate = ". The damage can't be prevented";
    internal const string Joined = " and the damage can't be prevented";

    internal override string Id => "unpreventable-hit";
    internal override bool Candidate(string paragraph) =>
        paragraph.Contains(" damage to ", StringComparison.Ordinal)
        && paragraph.Contains("damage can't be prevented", StringComparison.Ordinal);
    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);
    internal override bool ReferencesStayInParagraph => true;

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => null;

    internal override (SpellDef Spell, string? Self)? ReadSpell(string words, CardEntity face)
    {
        var suffix = words.EndsWith(Separate, StringComparison.Ordinal) ? Separate
            : words.EndsWith(Joined, StringComparison.Ordinal) ? Joined : null;
        if (suffix is null || SourceDamagePhrase.Read(words[..^suffix.Length]) is not { } hit
            || !SelfReference.IsWholeReference(hit.Source, face)
            || SourceDamagePhrase.TargetOf(hit.Recipient, face, Grammar.Engine.Start(face), upToOne: false) is not { } target)
            return null;
        var damage = new EffectDef.DealDamage(new Affected.Target(0), hit.Amount)
        {
            CantBePrevented = true,
            PrintedSource = suffix == Joined ? hit.Source : null,
        };
        return (new(Seq.Of(target), damage), hit.Source);
    }

    internal override bool Accepts(SpellDef spell) => spell is
    {
        Effect: EffectDef.DealDamage { CantBePrevented: true, Recipient: Affected.Target { Slot: 0 }, Dealer: null },
        Targets: [{ } target],
    } && SourceDamagePhrase.IsDamageable(target, upToOne: false);

    internal override string? Render(SpellDef spell, string self) =>
        spell.Effect is EffectDef.DealDamage damage
        && SourceDamagePhrase.Print(self, damage.Amount, spell.Targets[0].Description) is { } hit
            ? hit + (damage.PrintedSource is null ? Separate : Joined) : null;
}
