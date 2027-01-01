using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldDeclarationRequirement() : CastHold(180, 180)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { Effect: EffectDef.RestrictCombat { Requirement: not null } or EffectDef.Instructions } spell) return false;
        if (spell.Effect is EffectDef.RestrictCombat rule)
            return !DeclarationRequirementPolicy.Worth(cast.Game, cast.Card, rule, spell.TargetRequests, spell: true);
        // Beside another instruction the block decides the cast, unless its blocker may be left out.
        return DeclarationRequirementPolicy.Read(spell.Effect) is { } forced
            && !(forced.BlockerSlot is { } slot && slot < spell.TargetRequests.Count && spell.TargetRequests[slot].MinTargets == 0)
            && DeclarationRequirementPolicy.FightOf(cast.Game, cast.Card, spell.Effect, spell.TargetRequests, spell: true).Worth <= 0;
    }
}

internal sealed class HoldDeclarationRequirementBeforeAttackers() : CastHold(0, beforeAttackers: 30)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is not { Effect: EffectDef.RestrictCombat { Requirement.Action: DeclarationAction.Attack } attack } spell
        || !DeclarationRequirementPolicy.Worth(cast.Game, cast.Card, attack, spell.TargetRequests, spell: true);
}
