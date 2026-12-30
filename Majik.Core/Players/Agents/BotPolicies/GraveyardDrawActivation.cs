using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Spend spare mana to turn a card in the graveyard into a draw.</summary>
internal sealed class GraveyardDrawActivation() : ActivationCheck(255, 255)
{
    private static bool ExilesItselfToDraw(IAbility ability) =>
        ability is ActivatedAbility
        {
            Source: ICard { Zone: ZoneType.Graveyard },
            Definition: ActivatedAbilityDef
            {
                ActivatedFrom: ZoneType.Graveyard,
                Effect: EffectDef.Draw or EffectDef.DrawIfYouDoDiscard or EffectDef.DrawThen
                    or EffectDef.Sequence { Steps: [EffectDef.Draw, ..] },
            } frame,
        } && frame.Costs.Contains(CostDef.ExileSelf.FromGraveyard);

    internal static bool Judges(IActivatedAbility ability) => ExilesItselfToDraw(ability);

    internal override void AddCandidates(Player self, ref List<IActivatedAbility>? candidates)
    {
        var graveyard = self.Zones.Graveyard.CardsView;
        for (var i = 0; i < graveyard.Count; i++)
        {
            var card = graveyard[i];
            if (card is Card materialized && !materialized.MayHaveAbility(static ability =>
                ExilesItselfToDraw(ability) || ability is ConditionalSelfGrant grant && ExilesItselfToDraw(grant.Ability)))
                continue;

            // Rule 113.6: the live abilities include the child of a conditional grant when it applies.
            var active = card.Abilities;
            for (var j = 0; j < active.Count; j++)
                if (active[j] is IActivatedAbility activation && Judges(activation))
                    (candidates ??= []).Add(activation);
        }
    }

    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
    {
        if (!Judges(ability)) return true;
        var price = ActivationLegality.PreviewManaCost(ability, self);
        if (PaymentOfferPolicy.ManaIsWantedForACard(self, price, price.CheapestTotal, protectCheaperSpells: true))
            return false;
        var frame = (ActivatedAbilityDef)((ActivatedAbility)ability).Definition!;
        var draw = frame.Effect.CardsTakenFromLibrary(
            new LibraryTakeProbe(self, (ICard)ability.Source, 0, game, [], DrawsOnly: true), self);
        return draw <= self.Zones.Library.Count;
    }
}
