using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Values live grants from their definitions and the public board (CR 109.5, 611.3a, 903.3).</summary>
internal static class StandingGrantPolicy
{
    internal static bool HarmsBearer(AbilityDef ability) => ability is TriggeredAbilityDef
    {
        When: TriggerDef.YourStep { Step: StepStateType.Upkeep },
        Effect: EffectDef.LoseLife { Who: LifeLosers.You, Amount: QuantityDef.Fixed { Value: > 0 } },
    } || UpkeepTax(ability) > 0;

    private static int UpkeepTax(AbilityDef ability) => ability is TriggeredAbilityDef
    {
        When: TriggerDef.YourStep { Step: StepStateType.Upkeep },
        Effect: EffectDef.MayPay { Form: EffectDef.PaymentForm.Unless,
            Otherwise: EffectDef.SacrificeSource, Price: CostDef.Mana price },
    } ? ManaCost.Parse(price.Cost).CheapestTotal : 0;

    // CR 603.3b. Put the most valuable object per mana closer to the top so its payment comes first.
    internal static double? ForUpkeepOrder(ITriggeredAbility trigger) =>
        trigger is TriggeredAbility { Definition: { } ability, Source: Permanent { IsPresentOnBattlefield: true } bearer }
        && UpkeepTax(ability) is > 0 and var tax ? (double)SacrificeTradePolicy.GiveUpValue(bearer) / tax : null;

    internal static bool Holds(GameContext game, ICard card)
    {
        if (card is not Permanent { Definition.Faces: [var face, ..] } source) return false;
        foreach (var ability in face.Abilities)
        {
            if (ability is not AbilityDef.Static { Effect: { Affects: ZoneSelector selector } effect }) continue;
            foreach (var part in effect.Parts)
            {
                if (part is not LayerPart.Abilities { Change: AbilityChange.AddAbilities { Added: var added } }) continue;
                if (AffectedGroupFamily.IsOwnedCommanderGroup(selector.Filter))
                    return !HasCommanderToUse(game, source, selector);
                foreach (var grant in added)
                {
                    var tax = UpkeepTax(grant);
                    if (tax > 0 && TaxesOwnBoardMore(game, source, selector, tax)) return true;
                }
            }
        }
        return false;
    }

    private static bool HasCommanderToUse(GameContext game, Permanent source, ZoneSelector selector)
    {
        var you = game.Self;
        if (you.Game?.Commanders is not { Commanders.Count: > 0 } commanders) return false;
        var scope = new LiveScope(source, you, you.Game.Services.Effects);
        foreach (var permanent in BattlefieldGroupGatherer.ControlledBy(you))
            if (permanent is Permanent { IsPresentOnBattlefield: true } bearer
                && LiveDefinition.Picks(selector, scope, bearer)) return true;

        // CR 903.8. The command zone and commander tax are public. One more land drop is a short wait.
        var nearMana = new ManaAvailability(PaymentContext.For(you)).Potential + 1;
        foreach (var card in you.Zones.Command.CardsView)
            if (card != source && commanders.IsCommander(card) && CurrentCharacteristics.HasType(card, CardType.Creature)
                && ManaCost.Parse(card.ManaCost ?? "").CheapestTotal + commanders.TaxOn(card, you) <= nearMana)
                return true;
        return false;
    }

    private static bool TaxesOwnBoardMore(GameContext game, Permanent source, ZoneSelector selector, int tax)
    {
        var you = game.Self;
        var scope = new LiveScope(source, you, you.Game?.Services.Effects);
        var own = 0;
        var strongestOpponent = 0;
        foreach (var player in game.AllPlayers)
        {
            if (player != you && !ContextOpponents.AreOpposed(you, player)) continue;
            var taxed = 0;
            foreach (var card in BattlefieldGroupGatherer.ControlledBy(player))
                if (card is Permanent { IsPresentOnBattlefield: true } bearer && LiveDefinition.Picks(selector, scope, bearer))
                    taxed++;
            if (player == you) own = taxed;
            else strongestOpponent = Math.Max(strongestOpponent, taxed);
        }
        return own > strongestOpponent && own * tax >= 3;
    }
}
