using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents.BotPolicies;

// CR 601.2f. A tax is held while it costs the bot more than it is worth: its price on the bot's own hand, less the
// body it brings and its price on the opponents' hands. Only public information about those counts: the cards revealed
// in them, their size (CR 402.3) and what their owners have shown on the battlefield and in the graveyard.
internal sealed class StaticSpellPrice() : CastHold(88, 88)
{
    // Of the cards in a hand nobody has seen, how many a tax on one kind of spell meets: lands and the other kinds are the rest.
    private const int UnseenPerTaxed = 3;

    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Card is not Permanent source || !Has(source, CostOperation.Increase)) return false;
        var own = Burden(cast.Game, cast.Self, cast.Self, source);
        // A hand shrinks as it is played, so a creature waits for a few of its spells and never for the last.
        if (CurrentCharacteristics.HasType(source, CardType.Creature)) own -= Rules.SpellManaValue.Of(source);
        // Counted in parts of one mana.
        own *= UnseenPerTaxed;
        if (own <= 0) return false;
        foreach (var foe in cast.Game.AllPlayers)
        {
            if (!foe.IsInGame || !CardData.ContextOpponents.AreOpposed(cast.Self, foe)) continue;
            own -= UnseenPerTaxed * Burden(cast.Game, cast.Self, foe, source) + UnseenBurden(cast.Game, foe, source);
            if (own <= 0) return false;
        }
        return true;
    }

    // One mana part for each unseen card and each mana of a tax that such a card may well pay: one on a card type, or
    // one on a color or creature type that this player has shown.
    private static int UnseenBurden(GameContext game, Player foe, Permanent source)
    {
        var unseen = 0;
        var hand = foe.Zones.Hand.CardsView;
        for (var i = 0; i < hand.Count; i++)
            if (!HiddenZoneReveals.IsPubliclyRevealed(hand[i])) unseen++;
        if (unseen == 0) return 0;

        var rise = 0;
        var abilities = source.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is CostModifierAbility { Definition: { ForecastsOnEntry: true, Operation: CostOperation.Increase,
                    Caster: not AffectedCaster.Controller } tax }
                && (AsksCardTypesOnly(tax.Filter) || HasShown(foe.Zones.Battlefield.CardsView, tax) || HasShown(foe.Zones.Graveyard.CardsView, tax)))
                rise += tax.Generic + tax.Pips.Total;
        return unseen * rise;

        bool HasShown(IReadOnlyList<ICard> cards, CostModifierDef tax)
        {
            for (var i = 0; i < cards.Count; i++)
            {
                IReadOnlySet<ManaColor>? colors = null;
                if (cards[i] is not Permanent { IsFaceDown: true } && tax.Applies(new(cards[i], foe, source, game.ActivePlayer), ref colors)) return true;
            }
            return false;
        }
    }

    private static bool AsksCardTypesOnly(CostSpellFilter? filter) => filter switch
    {
        null or CostSpellFilter.Any or CostSpellFilter.Type => true,
        CostSpellFilter.Except(var other) => AsksCardTypesOnly(other),
        CostSpellFilter.Both(var left, var right) => AsksCardTypesOnly(left) && AsksCardTypesOnly(right),
        CostSpellFilter.Either(var left, var right, _) => AsksCardTypesOnly(left) && AsksCardTypesOnly(right),
        _ => false,
    };

    private static int Burden(GameContext game, Player viewer, Player caster, ICard source)
    {
        var rise = 0;
        var hand = caster.Zones.Hand.CardsView;
        for (var i = 0; i < hand.Count; i++)
        {
            var card = hand[i];
            if (ReferenceEquals(card, source) || caster != viewer && !HiddenZoneReveals.IsPubliclyRevealed(card)
                || CurrentCharacteristics.HasType(card, CardType.Land)) continue;
            rise += Forecast(game, caster, card, null, source).CheapestTotal - Forecast(game, caster, card, null, null).CheapestTotal;
        }
        return rise;
    }

    internal static bool Has(Permanent card, CostOperation operation) =>
        card.MayHaveAbility(operation == CostOperation.Increase
            ? static ability => ability is CostModifierAbility { Definition: { ForecastsOnEntry: true, Operation: CostOperation.Increase } }
            : static ability => ability is CostModifierAbility { Definition: { ForecastsOnEntry: true, Operation: CostOperation.Reduce } });

    internal static ManaCost Forecast(GameContext game, Player caster, ICard spell, IAlternativeCost? alternative, ICard? source) =>
        CostReduction.Quote(spell, caster, game.AllPlayers, alternative, additional: null, face: null,
            xValue: null, game.ActivePlayer, announced: null, out _, arriving: source);
}
