using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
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
        if (effect is EffectDef.CreateCreatureTokens { HasInstructionValue: true } batch)
        {
            var amount = batch.Count is QuantityDef.Scaled scaled ? scaled.Inner : batch.Count;
            if (amount is not QuantityDef.InView { Expression: Quantity.CountOf
                { Selector: ZoneSelector { Zone: ZoneType.Battlefield } group } }) return null;
            var unavailable = choices.Take(chosenCount).Concat(TargetPoolDefaults.SacrificedByCosts(ability)).ToHashSet();
            var scope = new LiveScope(ability.Source as Permanent, controller, controller.Game?.Services.Effects);
            var countAfterCost = 0;
            foreach (var player in scope.Players)
                foreach (var card in player.Zones.Battlefield.CardsView)
                    if (card is Permanent { IsPresentOnBattlefield: true } permanent && !unavailable.Contains(permanent)
                        && LiveDefinition.Matches(group.Filter, scope, permanent)) countAfterCost++;
            var count = countAfterCost * (batch.Count is QuantityDef.Scaled by ? by.Multiplier : 1);
            return (int)TokenTriggerValue.CountedPoints(batch, controller, count,
                leaving: ability.Source is Permanent source && unavailable.Contains(source) ? source : null);
        }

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
        var legacyCount = controller.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card =>
            card.IsPresentOnBattlefield && !payments.Contains(card) && CurrentCharacteristics.HasSubtype(card, subtype));
        return legacyCount * (tokens.Power + tokens.Toughness);
    }
}
