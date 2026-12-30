using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Spend spare mana to turn a card in the graveyard into a draw.</summary>
internal sealed class GraveyardDrawActivation() : ActivationCheck(255, 255)
{
    internal static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition.Effect: EffectDef.Draw }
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
