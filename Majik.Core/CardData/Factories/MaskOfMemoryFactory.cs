using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.Core.Primitives;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Mask of Memory (Legions, {2}).
///
/// Artifact — Equipment. Oracle text:
///   "Whenever equipped creature deals combat damage to a player, you may
///    draw two cards. If you do, discard a card."
///   "Equip {1}"
///
/// ## Shape source
/// Card identity (name, {2}, Artifact — Equipment, colorless) is loaded from
/// <c>Majik.Core/CardData/Cards/mask-of-memory.json</c> via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> and built through
/// <see cref="CardDefinitionFactory"/>. The combat-damage trigger and the
/// Equip ability are attached in code below — the JSON ability schema expresses
/// neither a combat-damage-to-a-player loot trigger nor the equip ability, so
/// they are hand-rolled here (same posture as
/// <see cref="SwordOfLightAndShadowFactory"/>, the closest equipment analogue,
/// and <see cref="CuriosityFactory"/> for the optional-draw shape).
///
/// ## Implemented (v1)
/// - <b>Combat-damage-to-a-player trigger (CR 510 / CR 603.1)</b>: fires on a
///   <see cref="CombatDamageDealtEvent"/> whose
///   <see cref="CombatDamageDealtEvent.Source"/> is the currently-equipped
///   creature (<see cref="Permanent.AttachedTo"/>, read dynamically so
///   re-equipping / a control change redirects the trigger) AND whose
///   <see cref="DamageDealtEvent.TargetPlayer"/> is non-null (combat damage to a
///   player, not to a creature / planeswalker).
/// - <b>"You may draw two cards. If you do, discard a card." (loot, CR 121.1 /
///   701.9a)</b>: the "may" is asked as the trigger resolves (CR 603.5;
///   <see cref="OptionalTriggerBinder"/>). Two cards are drawn, then the
///   controller chooses one card to discard (<see cref="DiscardChoice"/>). The
///   discard happens only if at least one card was drawn ("If you do").
/// - <b>Equip {1} (CR 702.6)</b>: activated ability via the
///   <see cref="EquipActivatedAbility"/> primitive. v1 picker is deterministic:
///   the first creature on the controller's battlefield.
///
/// ## Lifecycle
/// The single-arg <see cref="Create(Player)"/> overload omits trigger-manager
/// wiring and produces the correct card shape with the trigger + Equip ability
/// attached but not registered — suitable for factory-shape / dispatch /
/// trigger-gating tests. The three-arg overload registers the combat trigger
/// with a <see cref="TriggerManager"/> so a live
/// <see cref="CombatDamageDealtEvent"/> queues the ability automatically.
///
/// ## Deferred (v1 gaps)
/// - <b>Attach-target prompt</b> for Equip — v1 picks the first controller-side
///   creature deterministically (inherited from
///   <see cref="EquipActivatedAbility"/>).
/// </summary>
[CardName("Mask of Memory")]
public static class MaskOfMemoryFactory
{
    public const string CardName = "Mask of Memory";
    public const string PrintedManaCost = "{2}";
    public const string EquipCost = "{1}";
    public const int DrawCount = 2;
    public const int DiscardCount = 1;

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("mask-of-memory");

    /// <summary>
    /// Construct Mask of Memory with the combat-damage loot trigger and Equip
    /// {1} attached. The trigger is NOT registered with a
    /// <see cref="TriggerManager"/>. Suitable for shape / dispatcher /
    /// trigger-gating tests.
    /// </summary>
    public static Artifact Create(Player owner) =>
        Create(owner, triggers: null, mayDraw: null);

    /// <summary>
    /// Construct Mask of Memory. When <paramref name="triggers"/> is supplied the
    /// combat-damage-to-a-player trigger is registered so a
    /// <see cref="CombatDamageDealtEvent"/> from the equipped creature (targeting
    /// a player) automatically queues the loot ability. <paramref name="mayDraw"/>
    /// can decline the draw as well as the trigger's own "you may" prompt
    /// (CR 603.5). The controller chooses the card to discard (CR 701.9a).
    /// </summary>
    public static Artifact Create(
        Player owner,
        TriggerManager? triggers,
        Func<bool>? mayDraw)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = (Artifact)CardDefinitionFactory.Build(Definition, owner);
        Permanent abilitySource = card;
        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // Combat-damage-to-a-player trigger — CR 510 / CR 603.1.
        //   "Whenever equipped creature deals combat damage to a player, you
        //    may draw two cards. If you do, discard a card."
        // ----------------------------------------------------------------
        var lootEffect = new Effect(
            $"{CardName}: equipped creature dealt combat damage to a player — you may draw two cards, if you do discard a card",
            async rc =>
            {
                // CR 603.3a — the ability's controller is the controller of the
                // equipment.
                var lootFor = rc.You(abilitySource);

                // CR 603.5 — "you may draw two cards": asked as the trigger
                // resolves (OptionalTriggerBinder); a supplied closure can
                // decline as well.
                if (mayDraw != null && !mayDraw()) return;

                // "Draw two cards." (CR 121.1) — count what is actually drawn so
                // the discard follows "if you do".
                var drawn = await Fx.DrawCardsAsync(lootFor, DrawCount, rc).ConfigureAwait(false);

                // "If you do, discard a card." Declining the draw (above) or
                // drawing nothing from an empty library skips it.
                if (drawn.Count == 0) return;
                await DiscardChoice.DiscardAsync(rc, lootFor, DiscardCount).ConfigureAwait(false);
            });

        var combatTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: new EventTriggerCondition<CombatDamageDealtEvent>((e, _) =>
            {
                // Combat damage to a PLAYER (non-null TargetPlayer), not to a
                // creature / planeswalker.
                if (e.TargetPlayer == null) return false;

                // Source must be the currently-equipped creature (read
                // dynamically so re-equipping redirects the trigger).
                var equipped = abilitySource.AttachedTo;
                if (equipped == null) return false;
                return ReferenceEquals(e.Source, equipped);
            }),
            effects: new IEffect[] { lootEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(combatTrigger);
        triggers?.RegisterTriggeredAbility(combatTrigger);

        // ----------------------------------------------------------------
        // Equip {1} — activated ability (CR 702.6).
        // ----------------------------------------------------------------
        card.AddAbility(new EquipActivatedAbility(source: card, cost: EquipCost));

        return card;
    }
}
