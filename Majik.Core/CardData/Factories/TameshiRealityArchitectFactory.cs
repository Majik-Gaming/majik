using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Tameshi, Reality Architect — {2}{U} Legendary Creature — Moonfolk Wizard 2/3.
///   "Whenever one or more noncreature permanents are returned to hand, draw a
///    card. This ability triggers only once each turn.
///    {X}{W}, Return a land you control to its owner's hand: Return target
///    artifact or enchantment card with mana value X or less from your
///    graveyard to the battlefield. Activate only as a sorcery."
///
/// The first ability is one trigger for the permanents that leave together
/// (CR 603.2c), limited on the object
/// (<see cref="TriggeredAbility.OnceEachTurnLine"/>). The second is a sorcery-speed
/// ability whose land the player chooses
/// (<see cref="ReturnPermanentYouControlCost"/>); X is announced before the
/// target (CR 601.2b-c), so only a card it reaches can be targeted, and the
/// mana value is checked again as it resolves (CR 608.2b). Neither holds a
/// player or a source, so another object can be given them (CR 707.2).
/// </summary>
[CardName("Tameshi, Reality Architect")]
public static class TameshiRealityArchitectFactory
{
    public const string CardName = "Tameshi, Reality Architect";
    public const string PrintedManaCost = "{2}{U}";
    public const int Power = 2;
    public const int Toughness = 3;

    private const string DrawLine =
        "Whenever one or more noncreature permanents are returned to hand, draw a card.";

    /// <summary>Tameshi as a game builds it; everything it does is on the card.</summary>
    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Create(ctx.Owner);
    }

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            supertypes: new[] { CardSupertype.Legendary },
            subtypes: new[] { CardSubtype.Moonfolk, CardSubtype.Wizard });

        card.SetOwner(owner);
        card.SetController(owner);

        AddNoncreatureReturnDrawTrigger(card, owner);
        AddReanimationAbility(card, owner);

        return card;
    }

    // "Whenever one or more noncreature permanents are returned to hand, draw a
    // card. This ability triggers only once each turn."
    private static void AddNoncreatureReturnDrawTrigger(Permanent card, Player owner)
    {
        var condition = new BatchedTriggerCondition(Triggers.OnLeavesBattlefield(static (e, _) =>
            e.FromZone == ZoneType.Battlefield
            && e.ToZone == ZoneType.Hand
            && !e.LkiHasType(CardType.Creature)));

        var draw = new Effect(
            $"{CardName}: draw a card (a noncreature permanent was returned to hand)",
            async rc => await Fx.DrawCardsAsync(rc.You(card), 1, rc).ConfigureAwait(false));

        card.AddAbility(new TriggeredAbility(
            source: card,
            controller: owner,
            condition: condition,
            effects: new IEffect[] { draw },
            // CR 113.6 — functions only from the battlefield.
            activeZones: new[] { ZoneType.Battlefield })
        {
            OnceEachTurnLine = DrawLine,
        });
    }

    // "{X}{W}, Return a land you control to its owner's hand: Return target
    //  artifact or enchantment card with mana value X or less from your
    //  graveyard to the battlefield. Activate only as a sorcery."
    private static void AddReanimationAbility(Creature card, Player owner)
    {
        // "Your" is whoever is choosing (CR 109.5). Until X is announced any
        // card could be reached.
        var targetRequest = TargetRequest.For(
            TargetSpec.Matching(
                "target artifact or enchantment card with mana value X or less from your graveyard",
                static view => GraveyardArtifactsAndEnchantments(view.Viewer, view.X)));

        var reanimateEffect = new Effect(
            $"{CardName}: return target artifact/enchantment card with mv ≤ X from your graveyard to the battlefield",
            async ctx =>
            {
                var controller = ctx.Controller;
                var x = ctx.ChosenX ?? 0;

                // CR 608.2b — the target is checked again as the ability resolves.
                var pick = ctx.ChosenTargets.Count > 0 && ctx.ChosenTargets[0].Count > 0
                    ? ctx.ChosenTargets[0][0] as ICard
                    : null;
                if (pick == null || pick.Zone != ZoneType.Graveyard
                    || !controller.Zones.Graveyard.ContainsCard(pick)
                    || !(CurrentCharacteristics.HasType(pick, CardType.Artifact) || CurrentCharacteristics.HasType(pick, CardType.Enchantment))
                    || ManaValueOf(pick) > x)
                {
                    return;
                }

                await Fx.ReturnFromGraveyardToBattlefieldAsync(pick, controller, ctx, ZoneServiceRegistry.Get(controller))
                    .ConfigureAwait(false);
            });

        card.AddAbility(new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[]
            {
                new ManaCostCost("{X}{W}"),
                new ReturnPermanentYouControlCost("a land", static p => CurrentCharacteristics.HasType(p, CardType.Land)),
            },
            effects: new IEffect[] { reanimateEffect },
            targetRequests: new[] { targetRequest },
            // "Activate only as a sorcery." (CR 117.1a / 307.5)
            sorcerySpeed: true,
            // Every verb reads its subject off the resolution context or the
            // player paying, so a granted copy of it is sound (CR 707.2, 613.1f).
            rebindSafe: true));
    }

    private static IReadOnlyList<object> GraveyardArtifactsAndEnchantments(Player controller, int? x) =>
        controller.Zones.Graveyard.GetCards()
            .Where(c => (CurrentCharacteristics.HasType(c, CardType.Artifact) || CurrentCharacteristics.HasType(c, CardType.Enchantment))
                && (x is not { } announced || ManaValueOf(c) <= announced))
            .Cast<object>()
            .ToList();

    /// <summary>CR 202.3 — mana value of a graveyard card.</summary>
    private static int ManaValueOf(ICard card) =>
        card is Card concrete
            ? concrete.ManaCostValue.TotalValue
            : Majik.Core.ValueObjects.ManaCost.Parse(card.ManaCost).TotalValue;
}
