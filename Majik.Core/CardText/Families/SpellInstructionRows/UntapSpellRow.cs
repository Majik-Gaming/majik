using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Untap up to two target creatures.": every chosen permanent still legal as the spell resolves changes, at once
/// (CR 115.1a, 608.2b, 701.26). The words are <see cref="TapWords"/>'s.</summary>
internal sealed class UntapSpellRow : SpellInstructionRow
{
    private const string Verb = "untap ";

    internal override string Id => "untap";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Untap ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        TapWords.Read(words, Verb, grammar) is { } who ? new EffectDef.Untap(who) : null;

    internal override bool Accepts(SpellDef spell) => spell is
    {
        Targets: [var target], Effect: EffectDef.Untap { Who: Affected.Target { Slot: 0, JoinedSource: null } who },
    } && who.Distributive == target.Max > 1 && TapWords.Proved(target);

    internal override string Render(SpellDef spell) => Verb + TargetPhraseFamily.Print(spell.Targets[0]);
}
