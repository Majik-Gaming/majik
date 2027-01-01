using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class DeclarationRequirementActivation() : ActivationCheck(200, 201)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        Worth(game, ability) is not false;

    internal override bool Urgent(GameContext game, IActivatedAbility ability) => Worth(game, ability) is true;

    internal static bool? Worth(GameContext game, IActivatedAbility ability) =>
        ability is ActivatedAbility { Source: ICard source, Definition: ActivatedAbilityDef
            { Effect: EffectDef.RestrictCombat { Requirement: not null } rule } } activation
            && !activation.Costs.Any(static cost => cost is ISacrificeChoiceCost)
            ? DeclarationRequirementPolicy.Worth(game, source, rule, activation.TargetRequests, spell: false)
            : null;
}
