using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.3a, 508.1c. Any event may protect its controller; a named attacker needs an event that names it.</summary>
internal sealed class ForbidAttackRow : TriggerInstructionRow
{
    internal const string Name = "forbid-attack";
    internal override string Id => Name;
    internal override bool Records(EffectDef effect) => effect is EffectDef.ForbidAttack;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.ForbidAttack
        { ProtectedPlayer: null, Who: Affected.Each or Affected.ThisObject or Affected.Target { Slot: 0 } };

    internal override TriggerOffer Needs(EffectDef effect)
    {
        if (effect is not EffectDef.ForbidAttack rule) return TriggerOffer.None;
        if (rule.AttackingPlayer is Affected.TriggeringPlayer) return TriggerOffer.Player;
        return rule.Who is Affected.ThisObject self ? Changes(self) : TriggerOffer.None;
    }

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.ForbidAttack { Who: Affected.Target }
            ? targets is [var target] && target == TargetSpec.CreaturePermanent : targets.Count == 0;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        ForbidAttackEffectFamily.Candidate(phrase.Text) ? ForbidAttackEffectFamily.Read(phrase, session, eventPlayer: true) : null;

    internal override bool Joins(EffectDef effect) => Matches(effect);
}
