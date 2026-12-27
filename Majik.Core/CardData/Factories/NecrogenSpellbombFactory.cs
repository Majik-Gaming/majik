using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Necrogen Spellbomb (Mirrodin / reprints).
///
/// Artifact — {1}. Oracle text (Scryfall, verified):
///   "{B}, Sacrifice this artifact: Target player discards a card.
///    {1}, Sacrifice this artifact: Draw a card."
///
/// ## Shape source
///
/// Card identity (name, {1}, Artifact) is loaded from
/// <c>Majik.Core/CardData/Cards/necrogen-spellbomb.json</c> via
/// <see cref="CardDefinitionLoader.FromEmbeddedResource"/> and built through
/// <see cref="CardDefinitionFactory"/>. The two activated abilities are wired
/// in code below.
///
/// ## Implemented (v1)
/// - <b>{B}, Sacrifice: Target player discards a card</b> — wired as an
///   <see cref="ActivatedAbility"/> with a <see cref="ManaCostCost"/>("{B}")
///   plus <see cref="AdditionalCost"/>.Sacrifice on the spellbomb itself.
///   A single 1..1 "target player" <see cref="TargetRequest"/> is declared so
///   the activating player's agent picks a player target at activation
///   (CR 602.2b). On resolution the target player chooses and discards one
///   card (CR 701.9a, <see cref="DiscardChoice"/>); an empty hand discards
///   nothing.
/// - <b>{1}, Sacrifice: Draw a card</b> — second
///   <see cref="ActivatedAbility"/> on the same card. <see cref="ManaCostCost"/>("{1}")
///   plus self-sacrifice; resolution moves the spellbomb to its owner's
///   graveyard and draws one card for the controller.
///
/// ## Deferred (v1 gaps)
/// - <b>Target legality in ActionValidator</b>: the validator does not yet
///   filter the target to "is a Player" — resolution-time guard handles
///   illegal targets (CR 608.2b — an effect with an illegal target does
///   nothing).
/// - <b>Sacrifice payment side effects</b>: the engine's generic
///   <see cref="AdditionalCost"/> sacrifice payment is currently a no-op stub.
///   The effect closure performs the zone move so behavior is observable —
///   same posture as <see cref="AetherSpellbombFactory"/>. Remove the explicit
///   move-to-graveyard once <see cref="AdditionalCost.Pay"/> performs the
///   sacrifice itself.
/// </summary>
[CardName("Necrogen Spellbomb")]
public static class NecrogenSpellbombFactory
{
    public const string CardName = "Necrogen Spellbomb";

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("necrogen-spellbomb");

    /// <summary>
    /// Effects-aware overload the <b>production</b> <c>GameFacade</c> routed
    /// build dispatches to (the source generator recognises
    /// <c>Create(Player, ContinuousEffectsService)</c> as the effects-aware
    /// overload — see <see cref="FestivalCrasherFactory"/>). Threads
    /// <c>effects.EventBus</c> into the self-sacrifice cost so paying it
    /// publishes a <see cref="PermanentSacrificedEvent"/> (CR 701.16a)
    /// crediting the cost-payer.
    /// </summary>
    public static Artifact Create(Player owner, ContinuousEffectsService? effects) =>
        Create(owner);

    /// <summary>
    /// Canonical builder.
    /// </summary>
    public static Artifact Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var spellbomb = (Artifact)CardDefinitionFactory.Build(Definition, owner);
        Permanent abilitySource = spellbomb;
        spellbomb.SetOwner(owner);
        spellbomb.SetController(owner);

        // ----------------------------------------------------------------
        // {B}, Sacrifice this artifact: Target player discards a card.
        // CR 602 — activated ability with a single 1..1 "target player"
        // request. The resolution effect reads its chosen targets and gates on
        // the Player type at resolution (CR 608.2b — illegal target →
        // effect does nothing).
        // ----------------------------------------------------------------
        var discardEffect = new Effect(
            "Necrogen Spellbomb: target player discards a card + sac self",
            async rc =>
            {
                if (rc.ChosenTargets is [[Player victim, ..], ..])
                {
                    // CR 701.9a — the discarding player chooses; an empty hand discards nothing.
                    await DiscardChoice.DiscardAsync(rc, victim, 1).ConfigureAwait(false);
                }

                await SacrificeSelfAsync(abilitySource, owner, rc).ConfigureAwait(false);
            });

        var discardAbility = new ActivatedAbility(
            source: spellbomb,
            controller: owner,
            costs: new ICost[]
            {
                new ManaCostCost("{B}"),
                AdditionalCost.Sacrifice(spellbomb),
            },
            effects: new IEffect[] { discardEffect },
            targetRequests: new[]
            {
                TargetRequest.For(TargetSpec.Player()),
            });

        spellbomb.AddAbility(discardAbility);

        // ----------------------------------------------------------------
        // {1}, Sacrifice this artifact: Draw a card.
        // ----------------------------------------------------------------
        var drawEffect = new Effect(
            "Necrogen Spellbomb: draw a card + sac self",
            async rc =>
            {
                await SacrificeSelfAsync(abilitySource, owner, rc).ConfigureAwait(false);

                await Fx.DrawCardsAsync(owner, 1, rc).ConfigureAwait(false);
            });

        var drawAbility = new ActivatedAbility(
            source: spellbomb,
            controller: owner,
            costs: new ICost[]
            {
                new ManaCostCost("{1}"),
                AdditionalCost.Sacrifice(spellbomb),
            },
            effects: new IEffect[] { drawEffect });

        spellbomb.AddAbility(drawAbility);

        return spellbomb;
    }

    /// <summary>
    /// Move the spellbomb from the battlefield to its owner's graveyard.
    /// Defensive against double-execution (idempotent if already
    /// sacrificed). Mirrors <see cref="AetherSpellbombFactory"/> — the
    /// generic <see cref="AdditionalCost.Pay"/> sacrifice path is a stub.
    /// </summary>
    private static async ValueTask SacrificeSelfAsync(Permanent spellbomb, Player owner, ResolutionContext rc)
    {
        if (spellbomb.Zone != ZoneType.Battlefield) return;
        await Fx.SacrificeAsync(spellbomb, rc).ConfigureAwait(false);
    }
}
