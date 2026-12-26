using Majik.Core.Primitives;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Wrenn and Six (Modern Horizons, {R}{G}).
///
/// Legendary Planeswalker — Wrenn, starting loyalty 3.
/// Oracle text:
///   "+1: Return up to one target land card from your graveyard to your hand.
///    −1: Lands you control gain reach and '{T}: This land deals 1 damage to
///         any target' until end of turn.
///    −7: You get an emblem with 'Instant and sorcery cards in your graveyard
///         have retrace.'"
///
/// ## Implemented (v1)
/// - Legendary Planeswalker with loyalty 3, Wrenn subtype, mana cost {R}{G}.
/// - <b>+1</b>: returns the first land card in controller's graveyard to
///   hand. v1 auto-pick — LoyaltyAbility doesn't yet declare
///   <see cref="TargetRequest"/>s. If no land is in the graveyard the
///   effect no-ops (still legal — "up to one").
/// - <b>-7 emblem</b>: an <see cref="Emblem"/> of the activating player that gives the
///   instant and sorcery cards in their graveyard retrace (CR 702.81).
///
/// ## Deferred (v1 gaps)
/// - <b>-1 lands-gain-reach-and-ping</b>: requires granting both a keyword
///   (Reach on a non-creature) and a new activated ability to a batch of
///   permanents until end of turn. The engine doesn't yet have an
///   "until end of turn — grant ability to controlled lands" continuous-
///   effect primitive. v1 wires the loyalty cost with a no-op body so the
///   loyalty change still applies.
/// - <b>Targeting prompt</b>: +1 picks the first land in graveyard
///   deterministically rather than via the agent.
/// </summary>
[CardName("Wrenn and Six")]
public static class WrennAndSixFactory
{
    /// <summary>
    /// Construct Wrenn and Six. The +1 lands-from-graveyard effect operates
    /// purely on the owner's graveyard so no resolver is needed. -7 creates
    /// an emblem in the owner's command zone (CR 114).
    /// </summary>
    public static Planeswalker Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var wrenn = new Planeswalker(
            name: "Wrenn and Six",
            manaCost: "{R}{G}",
            startingLoyalty: 3,
            supertypes: new[] { CardSupertype.Legendary },
            subtypes: new[] { CardSubtype.Wrenn });

        wrenn.SetOwner(owner);
        wrenn.SetController(owner);

        // -- +1: Return up to one target land card from your graveyard to
        //        your hand. v1 auto-picks the first land in the graveyard.
        // #3919 — targets are chosen as each ability is activated (CR
        // 602.2b). A direct activation with no game keeps the old pick: the
        // first land card in the owner's graveyard.
        wrenn.AddAbility(TargetedLoyalty.Create(wrenn, +1,
            LoyaltyTarget.CardInYourGraveyard("Return up to one target land card from your graveyard to your hand",
                BotIntent.CardAdvantage, c => CurrentCharacteristics.HasType(c, CardType.Land)),
            (_, targets) =>
            {
                if (targets.Count == 0 || targets[0] is not ICard pick) return; // "up to one" — empty is legal
                var you = pick.Owner ?? owner;
                you.Zones.Graveyard.RemoveCard(pick);
                you.Zones.Hand.AddCard(pick);
                pick.SetZone(ZoneType.Hand);
            },
            () => owner.Zones.Graveyard.GetCards().Where(c => CurrentCharacteristics.HasType(c, CardType.Land)).Take(1)));

        // -- -1: Wrenn and Six deals 1 damage to any target (CR 120).
        wrenn.AddAbility(TargetedLoyalty.Create(wrenn, -1,
            LoyaltyTarget.AnyTarget("Wrenn and Six deals 1 damage to any target"),
            (_, targets) => Fx.DealDamageAny(targets[0], 1)));

        // -- -7: emblem with "Instant and sorcery cards in your graveyard have
        //        retrace." (CR 114, 702.81). The activating player gets it.
        Permanent source = wrenn;
        wrenn.AddAbility(new LoyaltyAbility(wrenn, -7, rc =>
        {
            var you = rc.You(source);
            var emblem = new Emblem(
                controller: you,
                sourceName: "Wrenn and Six — retrace emblem",
                abilities: Array.Empty<IAbility>());
            you.AddEmblem(emblem);
            emblem.Permit(ZonePlayPermission.Retrace(IsInstantOrSorceryCard));
        }));

        return wrenn;
    }

    // CR 709.4, 712.6a, 716.4 — the card as it is in the graveyard, not a face it
    // could be cast as: an adventurer or a creature-front double-faced card is no
    // instant or sorcery card.
    private static bool IsInstantOrSorceryCard(ICard card)
    {
        if (card is not Card { AdventureSpec: null } concrete) return false;
        return concrete is { MdfcState: not null, PrintedDefinition: { Faces.Count: > 1 } print }
            ? print.Faces[0].Printed.Types.Any(t => t is CardType.Instant or CardType.Sorcery)
            : CurrentCharacteristics.HasType(concrete, CardType.Instant) || CurrentCharacteristics.HasType(concrete, CardType.Sorcery);
    }
}
