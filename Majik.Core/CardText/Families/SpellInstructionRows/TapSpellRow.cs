using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Tap up to two target creatures.": every chosen permanent still legal as the spell resolves changes, at once
/// (CR 115.1a, 608.2b, 701.26). The words are <see cref="TapWords"/>'s.</summary>
internal sealed class TapSpellRow : SpellInstructionRow
{
    private const string Verb = "tap ";

    internal override string Id => "tap";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Tap ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        TapWords.Read(words, Verb, grammar) is { } who ? new EffectDef.Tap(who) : null;

    internal override bool Accepts(SpellDef spell) => spell is
    {
        Targets: [var target], Effect: EffectDef.Tap { Who: Affected.Target { Slot: 0, JoinedSource: null } who },
    } && who.Distributive == target.Max > 1 && TapWords.Proved(target);

    internal override string Render(SpellDef spell) => Verb + TargetPhraseFamily.Print(spell.Targets[0]);
}
