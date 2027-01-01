using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldDeclarationRequirement() : CastHold(180, 180)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is { Effect: EffectDef.RestrictCombat { Requirement: not null } rule } spell
        && !DeclarationRequirementPolicy.Worth(cast.Game, cast.Card, rule, spell.TargetRequests, spell: true);
}

internal sealed class HoldDeclarationRequirementBeforeAttackers() : CastHold(0, beforeAttackers: 30)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is not { Effect: EffectDef.RestrictCombat { Requirement.Action: DeclarationAction.Attack } attack } spell
        || !DeclarationRequirementPolicy.Worth(cast.Game, cast.Card, attack, spell.TargetRequests, spell: true);
}
