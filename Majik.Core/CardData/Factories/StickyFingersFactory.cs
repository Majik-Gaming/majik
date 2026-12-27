using System.Linq;
using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.Core.Primitives;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Sticky Fingers (Streets of New Capenna, {R}).
///
/// Enchantment — Aura. Oracle text (verified against the printed card):
///   "Enchant creature
///    Enchanted creature has menace and \"Whenever this creature deals combat
///    damage to a player, create a Treasure token.\"
///    When enchanted creature dies, draw a card."
///
/// ## Shape source
/// Card identity (name, {R}, Enchantment — Aura, red) is loaded from
/// <c>Majik.Core/CardData/Cards/sticky-fingers.json</c> via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> and built through
/// <see cref="CardDefinitionFactory"/>. The granted keyword + abilities are
/// hand-wired below — the JSON ability schema does not express a granted
/// combat-damage→Treasure trigger nor a leaves-the-battlefield draw, so they
/// follow the established Aura patterns of <see cref="CuriosityFactory"/> /
/// <see cref="RagavanNimblePilfererFactory"/> (combat-damage→token trigger),
/// and <see cref="FalkenrathNobleFactory"/> (dies trigger via
/// <see cref="CardMovedEvent"/> Battlefield→Graveyard).
///
/// ## Implemented (v1)
/// - Enchantment — Aura at {R}; ETB-attach plumbing via the shared
///   <see cref="AuraSpellDefinitionBuilder"/> path (<see cref="BuildSpellDefinition"/>;
///   "Enchant creature" — CR 702.5b / 303.4c). On resolution the aura enters
///   already attached to the chosen creature (CR 303.4f).
/// - <b>Granted Menace (CR 702.111)</b>: a Layer 6
///   <see cref="Majik.Core.Effects.AbilityEffects"/> grant of the keyword to the
///   enchanted creature, registered through the card build context while the
///   Aura is on the battlefield (CR 611.3a, 400.7).
/// - <b>Granted combat-damage→Treasure trigger (CR 510 / 603.1)</b>:
///   "Whenever this creature deals combat damage to a player, create a Treasure
///   token." Per CR 603.3c the granted ability is controlled by the enchanted
///   creature's controller; "this creature" = the enchanted creature
///   (<see cref="Permanent.AttachedTo"/>, read dynamically so a control-change
///   redirects the trigger). The condition matches a
///   <see cref="CombatDamageDealtEvent"/> whose <c>Source</c> is the currently-
///   enchanted creature AND whose <c>TargetPlayer</c> is non-null (a player, not
///   a creature/planeswalker). On resolution a Treasure token is created under
///   the enchanted creature's controller via <see cref="CreatePredefinedTokenEffect"/>.
/// - <b>Aura's own dies trigger (CR 603.6e — leaves-the-battlefield)</b>:
///   "When enchanted creature dies, draw a card." Modelled as a
///   <see cref="CardMovedEvent"/> Battlefield→Graveyard trigger where the moved
///   card is the (last-known) enchanted creature. CR 603.6e — the trigger looks
///   back in time at the game state immediately before the creature left, so the
///   bearer is captured into <c>lastBearer</c> whenever the aura is observed
///   attached (and the condition also accepts the live <see cref="Permanent.AttachedTo"/>),
///   making it robust to whether the SBA detach (CR 704.5n) runs before or
///   after the move event. On resolution one card is drawn for the aura's
///   controller (CR 121.3).
///
/// ## Lifetime
/// - <see cref="Create(Player)"/> is the printed card with both triggered
///   abilities on it; <see cref="Create(CardBuildContext)"/> adds the menace
///   grant a game registers. The quoted combat-damage trigger is still the
///   Aura's own ability, so the card is not yet proved.
///
/// ## Deferred
/// - The quoted combat-damage trigger is to be granted to the creature (#4034).
/// </summary>
[CardName("Sticky Fingers")]
public static class StickyFingersFactory
{
    public const string CardName = "Sticky Fingers";
    public const string Slug = "sticky-fingers";
    public const string Cost = "{R}";

    /// <summary>Printed oracle text — kept for documentation parity.</summary>
    public static readonly IReadOnlyList<string> OracleText = new[]
    {
        "Enchant creature",
        "Enchanted creature has menace and \"Whenever this creature deals combat "
            + "damage to a player, create a Treasure token.\"",
        "When enchanted creature dies, draw a card.",
    };

    /// <summary>Granted keyword on the enchanted creature: Menace (CR 702.111).</summary>
    public const string GrantedKeyword = "Menace";

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource(Slug);

    /// <summary>
    /// The card as a game builds it: "Enchanted creature has menace" is
    /// registered while it is on the battlefield (CR 611.3a), for what it is
    /// attached to.
    /// </summary>
    public static Enchantment Create(CardBuildContext ctx)
    {
        var card = Create(ctx.Owner);
        ctx.ContinuousEffectWhileOnBattlefield(card, static source =>
            AbilityEffects.AttachedHas(source, GrantedAbility.Keyword(GrantedKeyword)));
        return card;
    }

    /// <summary>The printed card with its triggered abilities.</summary>
    public static Enchantment Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = (Enchantment)CardDefinitionFactory.Build(Definition, owner);
        Permanent abilitySource = card;
        card.SetOwner(owner);
        card.SetController(owner);

        // Last-known enchanted creature — captured for the look-back dies
        // trigger (CR 603.6e). Refreshed whenever the aura is observed attached.
        Creature? lastBearer = card.AttachedTo as Creature;

        Creature? CurrentBearer()
        {
            if (abilitySource.AttachedTo is Creature c)
            {
                lastBearer = c;
                return c;
            }
            return null;
        }

        // ----------------------------------------------------------------
        // Granted combat-damage→Treasure trigger — CR 510 / 603.1.
        //   "Whenever this creature deals combat damage to a player, create a
        //    Treasure token."
        // "this creature" = the enchanted creature (AttachedTo, dynamic). The
        // Treasure is created under the enchanted creature's controller
        // (CR 603.3c — the granted ability's controller).
        // ----------------------------------------------------------------
        var treasureEffect = new Effect(
            $"{CardName}: enchanted creature dealt combat damage to a player — create a Treasure token",
            ctx =>
            {
                var enchanted = lastBearer ?? abilitySource.AttachedTo as Creature;
                var controller = enchanted?.Controller ?? ctx.You(abilitySource);
                return new CreatePredefinedTokenEffect(PredefinedToken.Treasure, count: 1)
                    .ExecuteAsync(ctx with { Controller = controller });
            });

        var combatTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: new EventTriggerCondition<CombatDamageDealtEvent>((e, _) =>
            {
                if (e.TargetPlayer == null) return false;
                var enchanted = CurrentBearer();
                if (enchanted == null) return false;
                return ReferenceEquals(e.Source, enchanted);
            }),
            effects: new IEffect[] { treasureEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(combatTrigger);

        // ----------------------------------------------------------------
        // Aura's own dies trigger — CR 603.6e (leaves-the-battlefield ability).
        //   "When enchanted creature dies, draw a card."
        // Detected as a CardMovedEvent Battlefield→Graveyard of a creature this
        // Aura was attached to as it left (CR 603.10a). An Aura that had already
        // left, or moved elsewhere, does not match. Draw is for the aura's
        // controller (CR 121.3).
        // ----------------------------------------------------------------
        var drawEffect = new Effect(
            $"{CardName}: enchanted creature died — draw a card",
            async rc =>
            {
                // CR 109.5, 603.3a, 603.10a — "you" is the Aura's controller as it resolves.
                var drawFor = rc.You(abilitySource);
                await DrawOneAsync(drawFor, rc).ConfigureAwait(false);
            });

        var diesTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnLeavesBattlefield((e, _) =>
            {
                if (e.FromZone != ZoneType.Battlefield) return false;
                if (e.ToZone != ZoneType.Graveyard) return false;

                return e.LeftWithAttached(abilitySource);
            }),
            // Active in Battlefield (aura still on the battlefield at the moment
            // the bearer's move event fires) and Graveyard (self-death edge —
            // the aura may already be heading to the graveyard with its bearer).
            effects: new IEffect[] { drawEffect },
            activeZones: [ZoneType.Battlefield]);

        card.AddAbility(diesTrigger);

        return card;
    }

    /// <summary>
    /// Build the cast-time <see cref="SpellDefinition"/> for Sticky Fingers. The
    /// printed "Enchant creature" line (CR 702.5b / 303.4c) makes any creature a
    /// legal target. Filters the supplied battlefield to creatures; on resolve
    /// the aura enters already attached to the chosen target (CR 303.4f).
    /// </summary>
    public static SpellDefinition BuildSpellDefinition(
        Enchantment aura,
        IEnumerable<Permanent> battlefield)
    {
        ArgumentNullException.ThrowIfNull(aura);
        ArgumentNullException.ThrowIfNull(battlefield);

        return AuraSpellDefinitionBuilder.ForAura(
            aura,
            targetDescription: "target creature",
            battlefield: battlefield,
            predicate: p => p != null && CurrentCharacteristics.HasType(p, CardType.Creature));
    }

    /// <summary>
    /// Draw a single card for <paramref name="player"/> via raw library → hand
    /// zone moves. Empty-library halts the draw and stamps
    /// <see cref="Player.MarkTriedToDrawFromEmptyLibrary"/> so the SBA loop notes
    /// the loss condition (CR 704.5c / 120.3). Mirrors Curiosity's simple-draw shape.
    /// </summary>
    private static async ValueTask DrawOneAsync(Player player, ResolutionContext rc)
    {
        await Fx.DrawCardsAsync(player, 1, rc).ConfigureAwait(false);
    }
}
