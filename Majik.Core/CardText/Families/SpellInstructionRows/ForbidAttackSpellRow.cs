using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>CR 508.1c, 611.2c. One instruction that creates a restriction on attack declarations.</summary>
internal sealed class ForbidAttackSpellRow : SpellInstructionRow
{
    internal const string Name = "forbid-attack";
    internal override string Id => Name;
    internal override bool Candidate(string paragraph) => ForbidAttackEffectFamily.Candidate(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        Candidate(words.Text) && grammar.Read<EffectDef.ForbidAttack>(NodeKind.Effect, words) is { AttackingPlayer: null } ban
            ? ban : null;

    internal override bool JoinsSteps => true;

    internal override bool Accepts(SpellDef spell) => spell.Effect is EffectDef.ForbidAttack { Who: Affected.Each, AttackingPlayer: null, ProtectedPlayer: null }
        && spell.Targets.Count == 0
        || spell.Effect is EffectDef.ForbidAttack { Who: Affected.Target { Slot: 0 } }
        && spell.Targets is [var target] && target == TargetSpec.CreaturePermanent;

    internal override string? Render(SpellDef spell) => spell.Effect is EffectDef.ForbidAttack effect
        ? ForbidAttackEffectFamily.Words(effect) : null;
}
