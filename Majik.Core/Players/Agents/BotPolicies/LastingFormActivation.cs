using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Both bots turn their woken creature back into an enchantment only to escape a threat to it: the spell aimed at
/// the creature then has an illegal target (CR 608.2b), and combat loses it (CR 506.4).</summary>
internal sealed class LastingFormActivation() : ActivationCheck(121, 91)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => ability is not ActivatedAbility
            {
                Definition: ActivatedAbilityDef { Effect: EffectDef.BecomeForm { Type: CardType.Enchantment } },
                Source: Permanent source,
            }
            || PhaseOutPolicy.ThreatensCreature(game, source);
}
