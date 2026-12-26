using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;

namespace Majik.Core.CardData.Factories;

/// <summary>Kalitas's lifelink and pump ability. Its static replacement is read from its print.</summary>
[CardName("Kalitas, Traitor of Ghet")]
public static class KalitasTraitorOfGhetFactory
{
    public const string CardName = "Kalitas, Traitor of Ghet";
    public const string PrintedManaCost = "{2}{B}{B}";
    public const int Power = 3;
    public const int Toughness = 4;

    /// <summary>Mana cost of the "{2}{B}, Sacrifice another Vampire or
    /// Zombie: Put two +1/+1 counters on Kalitas" activated ability.</summary>
    public const string PumpActivationCost = "{2}{B}";

    /// <summary>+1/+1 counters placed by the pump activated ability.</summary>
    public const int PumpCounters = 2;

    public static Creature Create(Player owner) => Create(owner, eventBus: null);

    public static Creature Create(CardBuildContext ctx)
    {
        var card = Create(ctx.Owner, ctx.Services.EventBus);
        WouldDieBinder.Bind(card, ctx.Entity ?? EmbeddedCardRepository.Shared.GetByName(CardName),
            ctx.Services.Replacements, ctx.Services.Zones);
        return card;
    }

    private static Creature Create(Player owner, IEventBus? eventBus)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            supertypes: new[] { CardSupertype.Legendary },
            subtypes: new[] { CardSubtype.Vampire, CardSubtype.Warrior });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // CR 702.15 — Lifelink marker. Combat-side reads via
        // CombatAbilities; the marker keeps the keyword scan surface
        // uniform with Vault Skirge / Heliod's Sun-Crowned anointee.
        card.AddAbility(new KeywordAbility("Lifelink", card, owner));

        // ----------------------------------------------------------------
        // Activated ability — CR 602.1.
        //   "{2}{B}, Sacrifice another Vampire or Zombie:
        //    Put two +1/+1 counters on Kalitas."
        // Cost = ManaCostCost("{2}{B}") + a filtered sacrifice (another —
        // i.e. NOT Kalitas itself — Vampire OR Zombie the controller
        // controls). Effect = place two +1/+1 counters on Kalitas
        // (CR 122 / CR 121.6).
        //
        // RE-SOURCE-SAFE (agatha-kalitas-sac-counter-exile-rider-rebind):
        //   * EFFECT — reads the live ResolutionContext.Source (the ability's
        //     own source at resolution) rather than capturing `card`, so when
        //     Agatha's Soul Cauldron re-homes the ability the two +1/+1
        //     counters land on the BEARER, never the exiled Kalitas. Falls
        //     back to `card` only on the context-less legacy sync path. This
        //     is the self-counter-on-bearer reconstructable shape shared with
        //     Arcbound Ravager / Steel Overseer.
        //   * COST — the "Sacrifice another Vampire or Zombie" exclusion now
        //     captures `card` EXPLICITLY via the SacrificeFilteredCost
        //     excludeSelf seam (IRebindableCost), so RebindTo re-homes the
        //     "another" exclusion onto the new bearer — the bearer can't
        //     sacrifice ITSELF, but the original Kalitas becomes a legal
        //     sacrifice for the bearer's copy (CR 707.2 / 701.16). The mana
        //     cost carries no source and passes through unchanged.
        //   * rebindSafe: true — every effect reads its subject off the
        //     context and every source-capturing cost re-homes, so the whole
        //     ability is SOUND to RebindTo (the Agatha grant gates on this).
        // ----------------------------------------------------------------
        var pumpEffect = new Effect(
            $"{CardName}: put two +1/+1 counters on self",
            ctx =>
            {
                var subject = (ctx.Source as Permanent) ?? abilitySource;
                CountersService.Add(subject, CounterType.PlusOnePlusOne, PumpCounters);
                return ValueTask.CompletedTask;
            });

        var pumpAbility = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[]
            {
                new ManaCostCost(PumpActivationCost),
                new SacrificeFilteredCost(
                    p => CurrentCharacteristics.HasSubtype(p, CardSubtype.Vampire) || CurrentCharacteristics.HasSubtype(p, CardSubtype.Zombie),
                    "sacrifice another Vampire or Zombie",
                    eventBus,
                    excludeSelf: card),
            },
            effects: new IEffect[] { pumpEffect },
            rebindSafe: true);

        card.AddAbility(pumpAbility);

        return card;
    }
}
