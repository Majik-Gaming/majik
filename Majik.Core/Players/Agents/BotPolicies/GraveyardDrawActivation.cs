using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Spend spare mana to turn a card in the graveyard into a draw.</summary>
internal sealed class GraveyardDrawActivation() : ActivationCheck(255, 255)
{
    internal static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility
            { Source: ICard { Zone: ZoneType.Graveyard }, Definition: ActivatedAbilityDef { Effect: EffectDef.Draw } }
        && ability.Costs.Any(cost => cost is ExileSelfFromGraveyardCost);

    internal static IEnumerable<IActivatedAbility> Candidates(Player self) =>
        self.Zones.Graveyard.CardsView.SelectMany(card => card.Abilities.OfType<IActivatedAbility>()).Where(Judges);

    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
    {
        if (!Judges(ability)) return true;
        var price = ActivationLegality.PreviewManaCost(ability, self);
        return !PaymentOfferPolicy.ManaIsWantedForACard(self, price, price.CheapestTotal, protectCheaperSpells: true);
    }
}
