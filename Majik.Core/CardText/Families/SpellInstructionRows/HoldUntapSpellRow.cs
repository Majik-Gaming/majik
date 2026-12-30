using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Tap up to two target creatures. Those creatures don't untap during their controller's next untap step.": every
/// chosen permanent still legal as the spell resolves is tapped and held, one already tapped too (CR 608.2b, 701.26a,
/// 502.3). The words are <see cref="HoldUntapEffectFamily"/>'s.</summary>
internal sealed class HoldUntapSpellRow : SpellInstructionRow
{
    internal override string Id => "hold-untap";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Tap ", StringComparison.Ordinal)
        && paragraph.Contains(" next untap step", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        grammar.Read<EffectDef.DoesNotUntapNextStep>(NodeKind.Effect, words);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override bool Accepts(SpellDef spell) => spell is
    {
        Targets: [var target],
        Effect: EffectDef.DoesNotUntapNextStep { TapFirst: true, Who: Affected.Target { Slot: 0, JoinedSource: null } who },
    } && who.Distributive == target.Max > 1 && TapWords.Proved(target)
        || spell is
        {
            Targets: [var player],
            Effect: EffectDef.DoesNotUntapNextStep { TapFirst: true, Who: Affected.ControlledByTarget { Slot: 0 } },
        } && player == Majik.Core.Targeting.TargetSpec.Player();
}
