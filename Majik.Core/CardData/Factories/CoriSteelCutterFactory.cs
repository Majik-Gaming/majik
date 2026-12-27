using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Cori-Steel Cutter (Tarkir: Dragonstorm, {1}{R}).
///
/// Artifact — Equipment. Oracle text (Scryfall, 2025-04-11):
///   "Equipped creature gets +1/+1 and has trample and haste.
///    Flurry — Whenever you cast your second spell each turn, create a 1/1
///    white Monk creature token with prowess. You may attach this Equipment
///    to it.
///    Equip {1}{R}"
///
/// ## Implementation
///
/// - The static line is one effect held while the Equipment is on the
///   battlefield: +1/+1 (CR 613.4c, layer 7c) and trample and haste (CR 613.1f,
///   layer 6), both on whatever it is attached to (CR 613.6).
/// - Flurry reads the controller's turn history
///   (<see cref="Triggers.OnYouCastYourNthSpellEachTurn"/>). The Monk's prowess
///   is the token's keyword (CR 111.4). The attaching is the controller's choice
///   (CR 603.5); with a doubler they also choose the Monk.
/// - Equip {1}{R} (CR 702.6).
///
/// <see cref="Create(CardBuildContext)"/> is what a game builds;
/// <see cref="Create(Player)"/> is the shape, with no game to hold the static
/// line in.
/// </summary>
[CardName("Cori-Steel Cutter")]
public static class CoriSteelCutterFactory
{
    public const string CardName = "Cori-Steel Cutter";
    public const string PrintedManaCost = "{1}{R}";
    public const string EquipCost = "{1}{R}";

    private static readonly TokenFactory.TokenSpec Monk = new(
        1, 1, Subtypes: [CardSubtype.Monk], Keywords: ["Prowess"], Colors: [ManaColor.White]);

    /// <summary>Cori-Steel Cutter as a game builds it.</summary>
    public static Artifact Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var card = Create(ctx.Owner);
        StaticBonusFamily.Bind(new(card, ctx, faceOrdinal: 0), (1, 1), ["Trample", "Haste"]);
        return card;
    }

    /// <summary>The printed shape: the card and its abilities.</summary>
    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Artifact(
            name: CardName,
            manaCost: PrintedManaCost,
            subtypes: new[] { CardSubtype.Equipment });
        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnYouCastYourNthSpellEachTurn(2),
            effects: new IEffect[]
            {
                new Effect(
                    $"{CardName}: Flurry — create a 1/1 white Monk token with prowess; you may attach this Equipment to it",
                    CreateTheMonkAsync),
            },
            activeZones: new[] { ZoneType.Battlefield }));
        card.AddAbility(new EquipActivatedAbility(source: card, cost: EquipCost));
        return card;
    }

    private static async ValueTask CreateTheMonkAsync(ResolutionContext ctx)
    {
        if (ctx.Source is not Permanent cutter) return;
        var you = ctx.You(cutter);
        var monks = await TokenFactory.CreateEntrantsAsync(Monk, you, ctx).ConfigureAwait(false);
        await EquipmentEntry.AttachToOneOfAsync(
            ctx, cutter, monks.Entrants, you, may: $"{CardName}: attach this Equipment to the Monk token?").ConfigureAwait(false);
    }
}
