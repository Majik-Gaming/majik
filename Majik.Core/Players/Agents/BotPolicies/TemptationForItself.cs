using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>"Sacrifice this: … The Ring tempts you" gives up a permanent that is leaving anyway, or one worth less than the
/// temptation (CR 701.54).</summary>
internal sealed class TemptationForItself() : ActivationCheck(258, 258)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        ability is not ActivatedAbility { Source: Permanent source, Definition: ActivatedAbilityDef frame }
        || !Tempts(frame.Effect) || !frame.Costs.Any(static cost => cost is CostDef.SacrificeSelf)
        || RingChoices.Worth(game, permanent => permanent == source) > SacrificeTradePolicy.CostOfGivingUp(source);

    private static bool Tempts(EffectDef effect) => effect is EffectDef.KeywordAction { Action: KeywordActionKind.Tempt }
        || effect is EffectDef.Instructions joined && joined.Steps.Any(Tempts);
}
