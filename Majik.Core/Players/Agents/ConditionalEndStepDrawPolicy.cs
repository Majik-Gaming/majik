using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

internal static class ConditionalEndStepDrawPolicy
{
    internal static (int Draws, ConditionDef.PlayerCount? Condition, int Damage) Read(TriggeredAbilityDef frame)
    {
        if (frame is not
            {
                When: TriggerDef.EachPlayerStep { Step: StepStateType.End }, If: null, Optional: false,
                Effect: EffectDef.Instructions
                {
                    Steps: [EffectDef.PlayersDraw { Who: Drawers.TriggeringPlayer, Count: QuantityDef.Fixed draw },
                        EffectDef.Conditional
                        {
                            Condition: ConditionDef.PlayerCount
                            {
                                Who: ConditionDef.CountSubject.TheOpposingPlayer, Measure: ConditionDef.CountMeasure.Hand,
                            } condition,
                            Then: EffectDef.DealDamage
                            {
                                Dealer: null, Recipient: Affected.TriggeringPlayer, Amount: QuantityDef.Fixed damage,
                            },
                        }],
                },
            }) return default;
        return (Math.Max(0, draw.Value), condition, Math.Max(0, damage.Value));
    }

    internal static int ProjectedDamage(Player controller, IReadOnlyList<IAbility> abilities, Player drawer, int hand)
    {
        if (!ContextOpponents.AreOpposed(controller, drawer)) return 0;
        var result = 0;
        var ahead = 0;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is TriggeredAbility { Definition: { } frame }
                && Read(frame) is (var draws, { } condition, var damage))
            {
                while (draws-- > 0 && drawer.Replacements?.Prohibits(new DrawCardIntent(drawer) { Ahead = ahead }) != true)
                {
                    hand++;
                    ahead++;
                }
                if (condition.Matches(hand)) result += damage;
            }
        return result;
    }
}
