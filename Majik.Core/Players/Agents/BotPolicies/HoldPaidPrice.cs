using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Which price of a creature with dash, blitz, evoke or warp a bot pays (CR 118.9, 702.74a, 702.109a, 702.152a,
/// 702.185a). The mana cost is the default, as the creature stays; the keyword's price is taken when the creature attacks
/// well at once and the mana cost cannot be paid or the attack wins, and when what it does as it enters is worth the card.
/// A price is asked about only for a card that prints one.</summary>
internal sealed class HoldPaidPrice() : CastHold(99, 99)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        var game = cast.Game;
        var card = cast.Card;
        if (cast.Alternative is PrintedAlternativeCost { Spec.Keyword: { } keyword } price)
            return keyword switch
            {
                AlternativePriceKeyword.Dash or AlternativePriceKeyword.Blitz => !WorthRushing(game, card),
                AlternativePriceKeyword.Warp => !WorthWarping(game, card),
                AlternativePriceKeyword.Evoke => !WorthEvoking(game, card, price),
                _ => false,
            };
        // The mana cost is held only while the rushed creature would end the game and can be paid for now.
        return cast.Alternative is null
            && TurnCastPrice.On(card) is { Keyword: AlternativePriceKeyword.Dash or AlternativePriceKeyword.Blitz } spec
            && card.Zone == Zones.ZoneType.Hand && AttacksAtOnce(game, card) && Wins(game, (Permanent)card)
            && Payable(game, card, way => way is PrintedAlternativeCost { Spec.Keyword: { } k } && k == spec.Keyword);
    }

    // A dashed creature goes back and a blitzed one is sacrificed at the next end step: it has to attack, or do
    // something as it enters.
    private static bool WorthRushing(GameContext game, ICard card)
    {
        var attacks = AttacksAtOnce(game, card);
        if (!attacks && !EntersAndActs(card)) return false;
        return !Payable(game, card, static way => way is null) || attacks && Wins(game, (Permanent)card);
    }

    // CR 702.185a. A warped creature is exiled at the next end step and can be cast again later.
    private static bool WorthWarping(GameContext game, ICard card) =>
        game.ActivePlayer == game.Self && !Payable(game, card, static way => way is null)
        && (EntersAndActs(card) || card is Permanent creature && creature.HasEffectiveKeyword("Haste") && AttacksAtOnce(game, card));

    // CR 702.74a. The card is spent for what it does.
    private static bool WorthEvoking(GameContext game, ICard card, PrintedAlternativeCost price)
    {
        if (Payable(game, card, static way => way is null)) return false;
        if (NeedsATarget(card) && !ContextOpponents.Of(game.AllPlayers, game.Self)
                .Any(opponent => opponent.Zones.Battlefield.CardsView.Any(c => !CurrentCharacteristics.HasType(c, CardType.Land))))
            return false;
        // CR 118.9. A pitched price takes the card the hand misses least.
        return price.NamedCard is not { } named || ReferenceEquals(named, LeastMissed(game.Self, card, price));
    }

    private static ICard? LeastMissed(Player self, ICard spell, PrintedAlternativeCost price)
    {
        var lands = self.Zones.Battlefield.CardsView.Count(c => CurrentCharacteristics.HasType(c, CardType.Land));
        var hand = self.Zones.Hand.GetCards();
        return price.Eligible(0, spell, self)
            .OrderBy(card => hand.Count(other => other.Name == card.Name) > 1 ? 0 : 1)
            // A card far past the lands in play is missed less than one that can be cast now.
            .ThenBy(card => Rules.SpellManaValue.Of(card) is var value && value > lands + 2 ? -value : value)
            .ThenBy(card => card.Name, StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static bool Payable(GameContext game, ICard card, Func<IAlternativeCost?, bool> way)
    {
        var dry = new OfferDryRun(game, game.Self.Game?.Services.Effects);
        foreach (var option in CastOptions.Candidates(game.Self, game))
            if (ReferenceEquals(option.Card, card) && way(option.Alternative) && dry.Offer(option) is not null) return true;
        return false;
    }

    // CR 508.1a. Haste lets it attack this turn; it is worth it when some opponent cannot block it and live.
    private static bool AttacksAtOnce(GameContext game, ICard card)
    {
        if (card is not Permanent creature || game.ActivePlayer != game.Self || !game.CombatStillAhead
            || game.CurrentPhase != StepStateType.PreCombatMain || creature.HasEffectiveKeyword("Defender")
            || creature.GetEffectivePower() <= 0) return false;
        foreach (var opponent in ContextOpponents.Of(game.AllPlayers, game.Self))
            if (!Blockers(opponent, creature).Any(blocker => blocker.GetEffectivePower() >= creature.GetEffectiveToughness()
                    && blocker.GetEffectiveToughness() > creature.GetEffectivePower()))
                return true;
        return false;
    }

    // CR 704.5a. An opponent with no blocker for it and no more life than its power.
    private static bool Wins(GameContext game, Permanent creature) =>
        ContextOpponents.Of(game.AllPlayers, game.Self)
            .Any(opponent => opponent.LifeTotal <= creature.GetEffectivePower() && !Blockers(opponent, creature).Any());

    private static IEnumerable<Permanent> Blockers(Player opponent, Permanent attacker) =>
        opponent.Zones.Battlefield.CardsView.OfType<Permanent>().Where(blocker => !blocker.IsTapped
            && CurrentCharacteristics.HasType(blocker, CardType.Creature)
            && BlockLegality.CanBlock(blocker, attacker, attacker.Owner?.Game?.Services.Effects));

    // A hand-written card has no definition; its entry trigger is asked of the ability itself.
    private static IEnumerable<TriggeredAbilityDef> Triggers(ICard card) =>
        card is Permanent { Definition.Faces: [{ } face, ..] } ? face.Abilities.OfType<TriggeredAbilityDef>() : [];

    /// <summary>What it does as it enters needs nothing to aim at: it draws, makes or pumps.</summary>
    internal static bool ActsUnaimed(ICard card) => EntersAndActs(card) && !NeedsATarget(card);

    private static bool EntersAndActs(ICard card) =>
        card is Permanent { Definition: not null }
            ? Triggers(card).Any(trigger => trigger.When is TriggerDef.EntersSelf)
            : card.Abilities.OfType<TriggeredAbility>().Any();

    private static bool NeedsATarget(ICard card) =>
        Triggers(card).Any(trigger => trigger.When is TriggerDef.EntersSelf or TriggerDef.LeavesSelf && trigger.Targets.Count > 0);
}
