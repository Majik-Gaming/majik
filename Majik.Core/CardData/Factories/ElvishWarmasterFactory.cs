using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Elvish Warmaster (Kaldheim Commander — Creature —
/// Elf Warrior {1}{G} 2/2).
///
/// Oracle text (verified against Scryfall):
///   "Whenever one or more other Elves you control enter, create a 1/1 green
///    Elf Warrior creature token. This ability triggers only once each turn.
///    {5}{G}{G}: Elves you control get +2/+2 and gain deathtouch until end of
///    turn."
///
/// A go-wide Elf payoff: every turn the first other Elf (or batch of Elves)
/// entering coughs up another body, and the {5}{G}{G} overrun turns the swarm
/// lethal. The base shape (name, Creature — Elf Warrior, {1}{G}, 2/2) is
/// materialised from the embedded JSON definition (<c>elvish-warmaster.json</c>)
/// via <see cref="CardDefinitionLoader.FromEmbeddedResource(string)"/> +
/// <see cref="CardDefinitionFactory.Build"/>. The two abilities are layered on
/// top here — the JSON <c>AbilityDefinition</c> schema doesn't express an
/// ETB-watching once-per-turn token trigger nor a tribal overrun activated
/// ability (same posture as Imperious Perfect /
/// <see cref="CraterhoofBehemothFactory"/>).
///
/// ## Implemented (v1)
///
/// ### "Whenever one or more other Elves you control enter, create a 1/1 green Elf Warrior creature token. This ability triggers only once each turn." (CR 603.1 / 603.2c)
/// A <see cref="TriggeredAbility"/> over <see cref="CardMovedEvent"/> fires when
/// another permanent enters the controller's battlefield that is an Elf
/// (Stack/anywhere → Battlefield, controller-owned, has the Elf subtype, and is
/// NOT the Warmaster itself — "other"). On resolution it mints one 1/1 green Elf
/// Warrior token (CR 111 / 111.4) via the shared <see cref="TokenFactory"/>, routed
/// through the supplied <see cref="ZoneService"/> so token-ETB triggers chain
/// (CR 603.3). The minted Elf Warrior is itself an Elf, so it would re-trigger —
/// but it triggers only once each turn.
///
/// <b>"This ability triggers only once each turn."</b> is
/// <see cref="TriggeredAbility.OnceEachTurnLine"/>.
///
/// ### "{5}{G}{G}: Elves you control get +2/+2 and gain deathtouch until end of turn." (CR 602 / 613)
/// An <see cref="ActivatedAbility"/> costing {5}{G}{G}. On resolution it
/// snapshots the Elves the controller controls and, for each, registers a
/// <see cref="Majik.Core.Effects.PtEffects.PumpUntilEndOfTurn"/>(+2/+2, Layer 7c per CR 613.1c) and a
/// <see cref="AbilityEffects.GrantUntilEndOfTurn"/>("Deathtouch", Layer 6 per CR
/// 613.1c / 702.2). Both expire at cleanup (CR 514.2). Same temporary-team-pump
/// shape as <see cref="CraterhoofBehemothFactory.ApplyTrampleAndPump"/>, but
/// scoped to Elves and granting Deathtouch rather than Trample. Elves without a
/// wired <see cref="ContinuousEffectsService"/> no-op cleanly (shape-only guard).
///
/// ## Wiring overloads
/// - <see cref="Create(Player)"/> — single-arg dispatcher path
///   (<see cref="NamedCardFactory"/>). Both abilities are attached; the token
///   trigger is not registered with any <see cref="TriggerManager"/> here and
///   tokens land via raw zone moves (no <see cref="ZoneService"/>).
/// - <see cref="Create(Player, TriggerManager?, ZoneService?)"/> — registers the
///   token trigger and funnels token creation through the zone service.
///
/// ## Deferred (v1 gaps)
/// - <b>LTB unregister</b>: the registered until-end-of-turn effects are
///   self-expiring (CR 514.2); the token trigger's <c>activeZones</c> gates it to
///   the battlefield so it no-ops once the Warmaster leaves play.
/// </summary>
[CardName("Elvish Warmaster")]
public static class ElvishWarmasterFactory
{
    public const string CardName = "Elvish Warmaster";
    public const string Slug = "elvish-warmaster";

    public const int PumpPower = 2;
    public const int PumpToughness = 2;

    /// <summary>Granted evergreen keyword — CR 702.2 Deathtouch.</summary>
    public const string GrantedDeathtouch = "Deathtouch";

    /// <summary>
    /// Single-arg dispatcher path. Both abilities are attached structurally so
    /// the card shape is correct; the token trigger is not registered with any
    /// <see cref="TriggerManager"/> and tokens land via raw zone moves. This is
    /// the overload <see cref="NamedCardFactory"/> dispatches to.
    /// </summary>
    public static Creature Create(Player owner)
        => Create(owner, triggers: null, zoneService: null);

    /// <summary>
    /// Construct a fully-wired Elvish Warmaster.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="triggers">TriggerManager the token trigger registers with so
    /// an Elf-enter <see cref="CardMovedEvent"/> fires it automatically. May be
    /// null — the trigger is still attached to the card shape.</param>
    /// <param name="zoneService">Optional zone service so each minted Elf Warrior
    /// token publishes <see cref="CardMovedEvent"/> on ETB. When null, tokens are
    /// placed via raw zone moves.</param>
    public static Creature Create(
        Player owner,
        TriggerManager? triggers,
        ZoneService? zoneService)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (Creature — Elf Warrior,
        // {1}{G}, 2/2). The JSON carries no abilities — both are layered below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        BuildTokenTrigger(card, owner, triggers, zoneService);
        BuildOverrunAbility(card, owner);

        return card;
    }

    // --- Once-per-turn Elf-enters token trigger (CR 603.1 / 603.2c) --------

    private static void BuildTokenTrigger(
        Permanent card,
        Player owner,
        TriggerManager? triggers,
        ZoneService? zoneService)
    {
        // CR 603.1 / 603.2c — "Whenever one or more OTHER Elves YOU control
        // enter ..."
        //   * ToZone == Battlefield (something entered the battlefield),
        //   * the entering card is an Elf creature,
        //   * its controller is this card's controller ("you control"),
        //   * it is NOT the Warmaster itself ("other").
        var condition = new BatchedTriggerCondition(Triggers.AfterZoneChange((e, _) =>
        {
            if (e.ToZone != ZoneType.Battlefield) return false;
            if (ReferenceEquals(e.Card, card)) return false; // "other"
            if (e.Card is not Creature entered) return false;
            if (!CurrentCharacteristics.HasSubtype(entered, CardSubtype.Elf)) return false;

            var controller = card.Controller ?? owner;
            return ReferenceEquals(entered.Controller, controller);
        }));

        // CR 614.12: finish applying entry replacements before the token is on the battlefield.
        var tokenEffect = new Effect(
            $"{CardName}: create a 1/1 green Elf Warrior creature token",
            rc => TokenFactory.CreateOnBattlefieldAsync(
                new TokenFactory.TokenSpec(1, 1, [CardSubtype.Elf, CardSubtype.Warrior], Colors: [ManaColor.Green]),
                rc.You(card), 1, rc, fallback: ResolvingGame.Zones(rc, zoneService)));

        var tokenTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: condition,
            effects: new IEffect[] { tokenEffect },
            activeZones: new[] { ZoneType.Battlefield })
        {
            OnceEachTurnLine = "Whenever one or more other Elves you control enter, create a 1/1 green Elf Warrior creature token.",
        };

        card.AddAbility(tokenTrigger);
        triggers?.RegisterTriggeredAbility(tokenTrigger);
    }

    // --- {5}{G}{G} tribal overrun (CR 602 / 613) ---------------------------

    private static void BuildOverrunAbility(Permanent card, Player owner)
    {
        // CR 602 — "{5}{G}{G}: Elves you control get +2/+2 and gain deathtouch
        // until end of turn." On resolution each Elf the controller controls
        // gets a +2/+2 pump (Layer 7c) + a Deathtouch grant (Layer 6), both
        // until end of turn (CR 514.2). Same temporary-team-pump shape as
        // Craterhoof's ETB rider, scoped to Elves + granting Deathtouch.
        var overrunEffect = Effect.WithContext(
            $"{CardName}: Elves you control get +{PumpPower}/+{PumpToughness} and gain deathtouch until end of turn",
            rc => ApplyOverrun(rc.You(card)));

        var overrunAbility = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[] { new ManaCostCost("{5}{G}{G}") },
            effects: new IEffect[] { overrunEffect });

        card.AddAbility(overrunAbility);
    }

    /// <summary>
    /// Apply the {5}{G}{G} overrun rider to every Elf
    /// <paramref name="controller"/> controls at the moment this effect runs.
    /// Each Elf: +2/+2 pump (CR 613.1c Layer 7c) + Deathtouch grant (CR 613.1c
    /// Layer 6 / CR 702.2), both until end of turn (CR 514.2). Elves without a
    /// wired <see cref="ContinuousEffectsService"/> no-op cleanly.
    /// </summary>
    public static void ApplyOverrun(Player controller)
    {
        ArgumentNullException.ThrowIfNull(controller);

        // Snapshot to a list so same-step side effects don't disturb the
        // enumeration (mirrors CraterhoofBehemothFactory.ApplyTrampleAndPump).
        var elves = controller.Zones.Battlefield.GetCards()
            .Creatures()
            .Where(c => CurrentCharacteristics.HasSubtype(c, CardSubtype.Elf))
            .ToList();

        using var change = Majik.Core.Primitives.Fx.ChangeTogether(controller);
        foreach (var elf in elves)
        {
            // Shape-only safety — without a live ContinuousEffectsService the
            // grant/pump silently no-ops rather than NRE'ing.
            if (elf.ActiveEffects == null) continue;

            // CR 613.1c Layer 7c — +2/+2 pump (until end of turn).
            elf.ActiveEffects.Register(
                PtEffects.PumpUntilEndOfTurn(elf, PumpPower, PumpToughness));

            // CR 613.1c Layer 6 — Deathtouch grant (CR 702.2, until end of turn).
            elf.ActiveEffects.Register(
                AbilityEffects.GrantUntilEndOfTurn(elf, GrantedDeathtouch));
        }
    }
}
