using Majik.Core.Decisions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Stoneforge Mystic (Worldwake, {1}{W}).
///
/// Creature — Kor Artificer 1/2. Oracle text:
///   "When Stoneforge Mystic enters, you may search your library for an
///    Equipment card, reveal it, put it into your hand, then shuffle.
///    {1}{W}, {T}: You may put an Equipment card from your hand onto the
///    battlefield."
/// </summary>
[CardName("Stoneforge Mystic")]
public static class StoneforgeMysticFactory
{
    /// <summary>
    /// Construct Stoneforge Mystic with no live ZoneService / TriggerManager
    /// wiring (the shape/dispatcher path). The ETB trigger is attached but
    /// not registered. The activated ability falls back to raw zone moves —
    /// suitable for unit / shape tests.
    /// </summary>
    public static Creature Create(Player owner) =>
        Create(owner, zoneService: null, triggers: null);

    /// <summary>
    /// Construct Stoneforge Mystic with optional runtime services.
    /// When <paramref name="zoneService"/> is supplied, the activated
    /// ability uses <see cref="ZoneService.MoveCard"/> for the
    /// hand → battlefield move (so ETB replacements + triggers on the
    /// Equipment fire). When <paramref name="triggers"/> is supplied, the
    /// ETB trigger is registered so a <see cref="CardMovedEvent"/> to
    /// the battlefield places it on the stack automatically.
    /// </summary>
    public static Creature Create(
        Player owner,
        ZoneService? zoneService,
        TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: "Stoneforge Mystic",
            manaCost: "{1}{W}",
            power: 1,
            toughness: 2,
            subtypes: new[] { CardSubtype.Kor, CardSubtype.Artificer });
        Permanent abilitySource = card;

        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // ETB triggered ability — CR 603.1.
        //   "When Stoneforge Mystic enters, you may search your library for
        //    an Equipment card, reveal it, put it into your hand, then
        //    shuffle."
        // v1: deterministic — take the first Equipment card in the library
        // (Artifact whose subtypes include Equipment). CR 701.20a shuffle is
        // wired via LibraryShuffle (publishes a LibraryShuffledEvent when an
        // EventBus is registered). Reveal-event emission is the only
        // outstanding gap (see class xmldoc).
        // ----------------------------------------------------------------
        var etbEffect = new Effect(
            "Stoneforge Mystic: tutor an Equipment to hand",
            async ctx =>
            {
                await LibrarySearch.RevealToHandAndShuffleAsync(ctx, ctx.You(abilitySource),
                    card => CurrentCharacteristics.HasSubtype(card, CardSubtype.Equipment),
                    "Equipment card", "Stoneforge Mystic", "stoneforge-mystic").ConfigureAwait(false);
            });

        var etbTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnEnterBattlefieldSelf(card),
            effects: new IEffect[] { etbEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(etbTrigger);
        triggers?.RegisterTriggeredAbility(etbTrigger);

        // ----------------------------------------------------------------
        // Activated ability — {1}{W}, {T}: You may put an Equipment card
        // from your hand onto the battlefield. The choice is made as it
        // resolves (CR 608.2d), and the Equipment enters unattached.
        //
        // RE-SOURCE-SAFE (agatha-stoneforge-mystic-source-migration): the
        // acting player is the controller of the LIVE ResolutionContext.Source
        // (the ability's own Source at resolution) rather than the captured
        // `card`/`owner`, falling back to `card`'s controller only on the
        // context-less legacy sync path. Marked RebindSafe below so Agatha's
        // Soul Cauldron re-homes the REAL put-Equipment-onto-battlefield
        // ability to a counter-bearing bearer via ActivatedAbility.RebindTo
        // (CR 707.2 / 613.1f) — the BEARER'S controller plays an Equipment from
        // THEIR hand onto the battlefield, never the exiled Stoneforge Mystic. The {T} cost auto-re-homes
        // (RebindTo Stage 1); the {1}{W} mana cost passes through and is paid by
        // the bearer's controller (the activating player), which is sound.
        // "Put an Equipment card from your hand onto the battlefield" is outside
        // OracleActivatedAbilityBinder's reconstructable set, so RebindTo of the
        // real ability is the only sound re-home.
        // ----------------------------------------------------------------
        var activatedEffect = new Effect(
            "Stoneforge Mystic: you may put an Equipment card from hand onto the battlefield",
            async ctx =>
            {
                var player = ctx.You(abilitySource);
                var equipment = player.Zones.Hand.GetCards()
                    .Where(static c => CurrentCharacteristics.HasSubtype(c, CardSubtype.Equipment)).ToList();
                if (equipment.Count == 0) return;
                var chosen = ctx.Decisions.IsSeated(player)
                    ? await ctx.Decisions.MayFromHandAsync(player, equipment, BotIntent.Buff, ctx.Ct).ConfigureAwait(false)
                    : equipment[0];
                if (chosen is null || chosen.Zone != ZoneType.Hand) return;
                await ZoneService.PutOntoBattlefieldAsync(chosen, player, ctx,
                    ReferenceEquals(player, owner) ? zoneService : null).ConfigureAwait(false);
            });

        var activatedAbility = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[]
            {
                new ManaCostCost("{1}{W}"),
                AdditionalCost.Tap(card),
            },
            effects: new IEffect[] { activatedEffect },
            rebindSafe: true);

        card.AddAbility(activatedAbility);

        return card;
    }
}
