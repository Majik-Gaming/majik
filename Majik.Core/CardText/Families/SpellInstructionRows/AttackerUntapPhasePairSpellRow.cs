using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>CR 500.8, 608.2c. Untap the earlier attackers together, then book the combat and main.</summary>
internal sealed class AttackerUntapPhasePairSpellRow : ListedSpellRow
{
    private const string Untap = "Untap all creatures that attacked this turn.";
    private static readonly IReadOnlyList<Instruction> List =
    [
        new("untap all creatures that attacked this turn. After this main phase, there is an additional combat phase followed by an additional main phase",
            null, _ => new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.Untap(new Affected.CreaturesThatAttackedThisTurn()),
                new EffectDef.AdditionalCombat(CombatAndMainAfterThisMain: true)))),
    ];

    private protected override IReadOnlyList<Instruction> Instructions => List;
    internal override string Id => "attacker-untap-phase-pair";
    internal override bool Candidate(string paragraph) => paragraph.StartsWith(Untap, StringComparison.Ordinal);
}
