using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Territorial Kavu (Modern Horizons 2, {R}{G}).
///
/// Creature — Kavu, printed */*. Oracle text:
///   "Domain — Territorial Kavu's power and toughness are each equal to the
///    number of basic land types among lands you control.
///    Whenever this creature attacks, choose one — Discard a card. If you do,
///    draw a card. / Exile up to one target card from a graveyard."
///
/// The size is a characteristic-defining ability, the card's own
/// (<see cref="CharacteristicPowerToughness"/>): it works in every zone, applies
/// in layer 7a on the battlefield (CR 604.3, 613.4a) and reads layer-4 land
/// retypes.
///
/// The attack trigger is modal (CR 700.2): the mode, then only that mode's
/// target, are chosen as it is put on the stack (CR 603.3c-d). The second mode
/// takes zero or one target (CR 115.1b, 601.2c) and acts only on a target still
/// legal as it resolves (CR 608.2b).
/// </summary>
[CardName("Territorial Kavu")]
public static class TerritorialKavuFactory
{
    public const string CardName = "Territorial Kavu";
    public const string PrintedManaCost = "{R}{G}"; // CR 202.1

    private const int LootMode = 0;
    private const int ExileMode = 1;

    private static readonly IReadOnlyList<string> Modes =
    [
        "Discard a card. If you do, draw a card.",
        "Exile up to one target card from a graveyard.",
    ];

    private static readonly IReadOnlyList<BotIntent> ModeIntents = [BotIntent.Draw, BotIntent.Removal];

    /// <summary>Build the card, with its characteristic-defining ability. The
    /// triggered abilities register with the supplied services when given.</summary>
    public static Creature Create(
        Player owner,
        TriggerManager? triggers = null)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: 0,
            toughness: 0,
            subtypes: new[] { CardSubtype.Kavu });

        card.SetOwner(owner);
        card.SetController(owner);

        // CR 604.3 — characteristic-defining ability: the card's own, in every zone.
        card.DefinePowerToughness(CharacteristicPowerToughness.Each(static ctx => ctx.Domain) with
        {
            PaymentRead = PaymentCharacteristicRead.Domain,
        });

        var attackTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnAttackSelf(card),
            effects: new IEffect[]
            {
                new Effect($"{CardName}: attack trigger — the chosen mode", ResolveAttackTriggerAsync),
            },
            activeZones: new[] { ZoneType.Battlefield },
            modeRequest: new ModeRequest(Modes, 1, 1, ModeIntents),
            targetRequests: new[]
            {
                TargetRequest.For(
                    TargetSpec.Target("up to one target card from a graveyard", min: 0, max: 1),
                    BotIntent.Removal,
                    modeIndex: ExileMode),
            });

        card.AddAbility(attackTrigger);
        triggers?.RegisterTriggeredAbility(attackTrigger);

        return card;
    }

    private static async ValueTask ResolveAttackTriggerAsync(ResolutionContext rc)
    {
        switch (rc.ChosenMode)
        {
            case LootMode:
                // CR 608.2c, 701.9a — the controller chooses the card; "if you
                // do": nothing discarded, nothing drawn.
                var discarded = await DiscardChoice.DiscardAsync(rc, rc.Controller, 1).ConfigureAwait(false);
                if (discarded.Count > 0)
                    await Fx.DrawCardsAsync(rc.Controller, 1, rc).ConfigureAwait(false);
                break;

            case ExileMode:
                // CR 608.2b — the chosen targets are only those still legal:
                // none or one card.
                await Fx.MoveToExileAsync(
                    rc.ChosenTargets.SelectMany(static slot => slot).OfType<ICard>().ToList(), rc).ConfigureAwait(false);
                break;
        }
    }
}
