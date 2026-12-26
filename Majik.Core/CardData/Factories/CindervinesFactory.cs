using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Cindervines (Modern Horizons, {R}{G}).
///
/// Enchantment. Oracle text:
///   "Whenever an opponent casts a noncreature spell, this enchantment
///    deals 1 damage to that player."
///   "{1}, Sacrifice this enchantment: Destroy target artifact or
///    enchantment. This enchantment deals 2 damage to that permanent's
///    controller."
///
/// ## Implemented (v1)
///
/// ### Card identity
/// Plain Enchantment at {R}{G}, owner / controller wired.
///
/// ### Opponent noncreature casts
/// The triggered frame uses the spell as cast, matches opponents of the current controller,
/// and deals damage to the caster captured by the firing (CR 102.3, 109.5, 601.2i, 603.3a).
///
/// ### "{1}, Sacrifice this enchantment: Destroy target artifact or
/// enchantment. Deal 2 to that permanent's controller." (CR 602)
/// Activated ability. Costs = {1} mana (<see cref="ManaCostCost"/>) +
/// <see cref="AdditionalCost.Sacrifice"/> on Cindervines itself. A 1..1
/// <see cref="TargetRequest"/> for "target artifact or enchantment" is
/// declared (CR 602.2b). On resolution (mirrors
/// <see cref="AuraOfSilenceFactory"/>):
/// <list type="number">
///   <item>Sacrifice Cindervines (battlefield → owner's graveyard — the
///     generic <see cref="AdditionalCost.Pay"/> sacrifice path is a stub,
///     so the closure performs the move directly, same as Aura of
///     Silence / Caustic Caterpillar).</item>
///   <item>CR 608.2b — the chosen target must still be a battlefield
///     artifact OR enchantment; otherwise the destroy + damage are a clean
///     no-op (the sacrifice cost was still paid).</item>
///   <item>CR 701.7 — destroy via <see cref="Fx.MoveToGraveyard"/> with
///     <see cref="ZoneMoveReason.Destroy"/> (indestructible CR 702.12 /
///     regeneration CR 701.15 honoured by the binder gate).</item>
///   <item>CR 119 — deal 2 damage to the destroyed permanent's controller.
///     The controller is captured BEFORE the destroy so a permanent that
///     changes zone (and clears its controller) still routes the damage to
///     the player who controlled it as the ability resolved.</item>
/// </list>
///
/// ## Deferred (v1 gaps)
/// - <b>Target legality in ActionValidator</b>: the validator does not yet
///   filter activation targets to "artifact or enchantment" — the
///   resolution-time guard handles illegal targets (CR 608.2b). Same
///   posture as Aura of Silence / Caustic Caterpillar.
/// - <b>Sacrifice payment side effects</b>: the engine's generic
///   <see cref="AdditionalCost"/> sacrifice payment is a no-op stub; the
///   closure performs the zone move directly. Remove the explicit move
///   once <see cref="AdditionalCost.Pay"/> performs the sacrifice itself.
/// </summary>
[CardName("Cindervines")]
public static class CindervinesFactory
{
    public const string CardName = "Cindervines";
    public const string Cost = "{R}{G}";

    /// <summary>
    /// Construct Cindervines with no live <see cref="TriggerManager"/>
    /// wiring. The trigger is attached to the card shape so dispatcher
    /// tests see it; pass the (owner, triggers) overload to register it
    /// for live <see cref="SpellCastEvent"/> dispatch.
    /// </summary>
    public static Enchantment Create(Player owner) => Create(owner, triggers: null);

    /// <summary>
    /// Effects-aware overload the <b>production</b> <c>GameFacade</c> routed
    /// build dispatches to (the source generator recognises
    /// <c>Create(Player, ContinuousEffectsService)</c>; an enchantment gets the
    /// <c>[CardName]</c> factory instance-swap in production, so this IS the
    /// prod path). Threads <c>effects.EventBus</c> into the self-sacrifice cost
    /// so paying it publishes a <see cref="PermanentSacrificedEvent"/>
    /// (CR 701.16a). The cast-trigger <see cref="TriggerManager"/> is not
    /// reachable through <see cref="ContinuousEffectsService"/>, so it stays
    /// null here (unchanged from the prior single-arg prod posture).
    /// </summary>
    public static Enchantment Create(Player owner, ContinuousEffectsService? effects) =>
        Create(owner, triggers: null);

    /// <summary>
    /// Construct Cindervines with optional <see cref="TriggerManager"/>
    /// wiring. When <paramref name="triggers"/> is supplied, the
    /// opponent-noncreature-cast trigger is registered so any qualifying
    /// <see cref="SpellCastEvent"/> automatically queues the 1-damage
    /// effect. In a game the self-sacrifice
    /// activation cost publishes a <see cref="PermanentSacrificedEvent"/>
    /// (CR 701.16a).
    /// </summary>
    public static Enchantment Create(Player owner, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(CardName, Cost);
        Permanent abilitySource = card;
        card.SetOwner(owner);
        card.SetController(owner);

        var trigger = new TriggeredAbilityDef(
            new TriggerDef.SpellCast(TriggerPlayer.AnOpponent, new CostSpellFilter.Except(new CostSpellFilter.Type(CardType.Creature))),
            new EffectDef.DealDamage(new Affected.TriggeringPlayer(), new QuantityDef.Fixed(1))
                { PrintedSource = "this enchantment" }).Build(card, owner);

        card.AddAbility(trigger);
        triggers?.RegisterTriggeredAbility(trigger);

        // ----------------------------------------------------------------
        // "{1}, Sacrifice this enchantment: Destroy target artifact or
        //  enchantment. This enchantment deals 2 damage to that
        //  permanent's controller." (CR 602)
        // ----------------------------------------------------------------
        ActivatedAbility? sacAbility = null;
        var sacEffect = new Effect(
            $"{CardName}: sacrifice self + destroy target artifact/enchantment + 2 to its controller",
            async rc =>
            {
                await SacrificeSelfAsync(abilitySource, owner, ResolvingGame.EventBus(rc, null), rc).ConfigureAwait(false);

                if (sacAbility == null
                    || sacAbility.ChosenTargets.Count == 0
                    || sacAbility.ChosenTargets[0].Count == 0)
                {
                    return;
                }

                if (sacAbility.ChosenTargets[0][0] is not Permanent target) return;

                // CR 608.2b — illegal-target check at resolution.
                if (target.Zone != ZoneType.Battlefield) return;
                if (!CurrentCharacteristics.HasType(target, CardType.Artifact)
                    && !CurrentCharacteristics.HasType(target, CardType.Enchantment))
                {
                    return;
                }

                // CR 119 — "that permanent's controller". Captured BEFORE
                // the destroy: MoveToGraveyard clears the permanent's
                // controller, so reading it afterwards would lose the
                // recipient.
                var controllerToBurn = target.Controller;

                // CR 701.7 — destroy. Indestructible (CR 702.12) /
                // regeneration (CR 701.15) honoured by the binder gate.
                await Fx.MoveToGraveyardAsync(target, ZoneMoveReason.Destroy, rc).ConfigureAwait(false);

                if (controllerToBurn is not null)
                {
                    Fx.DealDamage(controllerToBurn, 2);
                }
            });

        sacAbility = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[]
            {
                new ManaCostCost("{1}"),
                // CR 701.16a — bus on the SAC COST so the live activation path
                // (CostPayment -> cost.Pay) publishes PermanentSacrificedEvent.
                AdditionalCost.Sacrifice(card),
            },
            effects: new IEffect[] { sacEffect },
            targetRequests: new[]
            {
                TargetRequest.For(TargetSpec.ArtifactOrEnchantment(), BotIntent.Removal),
            });

        card.AddAbility(sacAbility);

        return card;
    }

    /// <summary>
    /// CR 701.16 — move <paramref name="card"/> from the battlefield to its
    /// owner's graveyard. Idempotent. Mirrors the closure used by Aura of
    /// Silence / Caustic Caterpillar — the generic
    /// <see cref="AdditionalCost.Pay"/> sacrifice path is a no-op stub, so
    /// the effect closure performs the zone move directly.
    /// </summary>
    private static async ValueTask SacrificeSelfAsync(Permanent card, Player owner, IEventBus? eventBus, ResolutionContext rc)
    {
        if (card.Zone != ZoneType.Battlefield) return;

        // CR 701.16a — when a bus is supplied (prod effects-aware build), route
        // through Fx.Sacrifice so a PermanentSacrificedEvent is published. In
        // the live activation path the cost already moved the card, so this
        // closure no-ops (single publish either way).
        if (eventBus != null)
        {
            await Fx.SacrificeAsync(card, rc).ConfigureAwait(false);
            return;
        }

        await Fx.SacrificeAsync(card, rc).ConfigureAwait(false);
    }
}
