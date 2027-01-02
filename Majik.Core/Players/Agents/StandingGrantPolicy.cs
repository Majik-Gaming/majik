using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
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
    internal static bool HarmsBearer(AbilityDef ability) => UpkeepHarm(ability) > 0 || UpkeepTax(ability) > 0;

    internal static int UpkeepHarm(AbilityDef ability) =>
        ability is TriggeredAbilityDef { When: TriggerDef.YourStep { Step: StepStateType.Upkeep }, Effect: var effect }
            ? effect.ControllerLifeThreat : 0;

    private static int UpkeepTax(AbilityDef ability) => ability is TriggeredAbilityDef
    {
        When: TriggerDef.YourStep { Step: StepStateType.Upkeep },
        Effect: EffectDef.MayPay { Form: EffectDef.PaymentForm.Unless,
            Otherwise: EffectDef.SacrificeSource, Price: CostDef.Mana price },
    } ? ManaCost.Parse(price.Cost).CheapestTotal : 0;

    // CR 603.3b. Put the most valuable object per mana closer to the top so its payment comes first.
    internal static double? ForUpkeepOrder(ITriggeredAbility trigger) =>
        trigger is TriggeredAbility { Definition: { } ability, Source: Permanent { IsPresentOnBattlefield: true } bearer }
        ? ability.Effect is EffectDef.CumulativeUpkeep upkeep ? CumulativeUpkeepPolicy.WorthPerMana(upkeep, bearer)
            : UpkeepTax(ability) is > 0 and var tax ? (double)SacrificeTradePolicy.GiveUpValue(bearer) / tax : null
        : null;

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
                    return HoldsBackground(game, source, selector);
                foreach (var grant in added)
                {
                    var harm = Math.Max(UpkeepTax(grant), UpkeepHarm(grant));
                    if (harm > 0 && HarmsOwnBoardMore(game, source, selector, harm)) return true;
                }
            }
        }
        return WantsRecipientsFirst(game, source, face);
    }

    // CR 611.3a. A noncreature that only grants abilities to a group can wait while we build that group.
    private static bool WantsRecipientsFirst(GameContext game, Permanent source, FaceDef face)
    {
        if (face.Spell is not null || face.Printed.Types.Contains(CardType.Creature) || face.Abilities.Count == 0
            || !face.Abilities.All(ability => ability is AbilityDef.Static
            {
                Effect.Affects: ZoneSelector { Zone: ZoneType.Battlefield },
                Effect.Parts: [LayerPart.Abilities { Change: AbilityChange.AddAbilities grants }],
            } && grants.Added.All(ability => ability is AbilityDef.Keyword or ProtectionGrantDef))
            || game.Self.Game is not { } live) return false;

        var scope = new LiveScope(source, game.Self, live.Services.Effects);
        foreach (var ability in face.Abilities.OfType<AbilityDef.Static>())
            foreach (var player in game.AllPlayers)
                foreach (var card in BattlefieldGroupGatherer.ControlledBy(player))
                    if (card is Permanent { IsPresentOnBattlefield: true } recipient
                        && LiveDefinition.Picks(ability.Effect.Affects, scope, recipient)) return false;

        var dryRun = new OfferDryRun(game, live.Services.Effects);
        var budget = dryRun.Mana.Potential;
        var price = ManaCost.Parse(source.ManaCost ?? "").CheapestTotal;
        return game.Self.Zones.Hand.CardsView.Any(card => CurrentCharacteristics.HasType(card, CardType.Creature)
            && ManaCost.Parse(card.ManaCost ?? "").CheapestTotal + price > budget
            && dryRun.WhyNotCast(card, alternative: null, additional: null) is null);
    }

    private static bool HoldsBackground(GameContext game, Permanent source, ZoneSelector selector)
    {
        var you = game.Self;
        if (you.Game is not { } live) return true;
        var commanders = live.Commanders;
        if (!commanders.Commanders.Any(info => info.Owner == you.Id)) return true;

        var scope = new LiveScope(source, you, live.Services.Effects);
        if (BattlefieldGroupGatherer.ControlledBy(you).Any(card => card is Permanent { IsPresentOnBattlefield: true } bearer
            && LiveDefinition.Picks(selector, scope, bearer))) return false;

        // CR 903.8. The command zone and commander tax are public. One more land drop is a short wait.
        var dryRun = new OfferDryRun(game, live.Services.Effects);
        var mana = dryRun.Mana.Potential;
        if (you.Zones.Command.CardsView.Any(card => commanders.Of(card)?.Owner == you.Id
            && CurrentCharacteristics.HasType(card, CardType.Creature)
            && Total(card) + commanders.TaxOn(card, you) <= mana + 1))
            return false;

        // Lands and other Backgrounds don't compete for this turn's mana, nor does a spell that leaves enough of it.
        return you.Zones.Hand.CardsView.Any(card => card != source && !CurrentCharacteristics.HasType(card, CardType.Land)
            && !CurrentCharacteristics.HasSubtype(card, CardSubtype.Background)
            && Total(card) + Total(source) > mana
            && dryRun.WhyNotCast(card, alternative: null, additional: null) is null);

        static int Total(ICard card) => ManaCost.Parse(card.ManaCost ?? "").CheapestTotal;
    }

    private static bool HarmsOwnBoardMore(GameContext game, Permanent source, ZoneSelector selector, int harm)
    {
        var you = game.Self;
        var scope = new LiveScope(source, you, you.Game?.Services.Effects);
        var own = 0;
        var strongestOpponent = 0;
        foreach (var player in game.AllPlayers)
        {
            if (player != you && !ContextOpponents.AreOpposed(you, player)) continue;
            var affected = 0;
            foreach (var card in BattlefieldGroupGatherer.ControlledBy(player))
                if (card is Permanent { IsPresentOnBattlefield: true } bearer && LiveDefinition.Picks(selector, scope, bearer))
                    affected++;
            if (player == you) own = affected;
            else strongestOpponent = Math.Max(strongestOpponent, affected);
        }
        return own > strongestOpponent && own * harm >= 3;
    }
}
