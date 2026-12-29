using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

internal static class SacrificeTokenGain
{
    // CR 602.2b, 608.2h. The cost is gone when the effect counts the controller's group.
    internal static int? Counted(EffectDef effect, IActivatedAbility ability, Player controller,
        IReadOnlyList<Permanent> choices, int chosenCount)
    {
        if (effect is not EffectDef.CreateCreatureTokens
            {
                Count: QuantityDef.InView
                {
                    Expression: Quantity.CountOf(ZoneSelector { Zone: ZoneType.Battlefield,
                        Filter: ObjectFilter.And(ObjectFilter.HasCardSubtype(var subtype), ObjectFilter.ControlledByYou),
                    }),
                },
            } tokens) return null;

        var payments = choices.Take(chosenCount).Concat(TargetPoolDefaults.SacrificedByCosts(ability)).ToHashSet();
        var count = controller.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card =>
            card.IsPresentOnBattlefield && !payments.Contains(card) && CurrentCharacteristics.HasSubtype(card, subtype));
        return count * (tokens.Power + tokens.Toughness);
    }
}
