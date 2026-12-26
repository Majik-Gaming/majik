using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Goblin Engineer (Modern Horizons, {1}{R}).
///
/// Creature — Goblin Artificer 1/2. Oracle text:
///   "When Goblin Engineer enters, you may search your library for an
///    artifact card, then put that card into your graveyard. If you do,
///    shuffle."
///   "{R}, {T}, Sacrifice an artifact: Return target artifact card from
///    your graveyard to the battlefield."
///
/// ## Implemented (v1)
/// - 1/2 Goblin Artificer with mana cost {1}{R}.
/// - <b>ETB tutor (CR 603.1 / CR 701.19a)</b>: When Goblin Engineer enters,
///   the controller's library is scanned deterministically for the first
///   artifact card; if found, it is moved Library → Graveyard. Mirrors
///   <see cref="TrinketMageFactory"/>'s ETB-tutor shape but the destination
///   is the graveyard rather than the hand. The "may" is auto-taken when
///   an eligible card exists.
/// - <b>Activated ability (CR 113.3b)</b>: <c>{R}, {T}, Sacrifice an
///   artifact</c>. Mana cost is a <see cref="ManaCostCost"/>; tap is
///   <see cref="AdditionalCost.Tap"/>. "Sacrifice an artifact" is a
///   generic permanent-class cost (not the source), so it is NOT
///   represented as a structural <see cref="AdditionalCost.Sacrifice"/>
///   bound to a specific permanent at construction time — the engine
///   does not yet have a "sacrifice any one of N permanents" cost class.
///   Instead the sacrifice is performed at resolution time by the
///   effect body (deterministic first-match — same trick used by
///   EngineeredExplosives / MishrasBauble / PerniciousDeed where the
///   AdditionalCost.Sacrifice Pay is a TODO stub).
/// - <b>Resolution (reanimate, CR 608)</b>: returns the first artifact
///   card in the controller's graveyard to the battlefield under the
///   controller's control. Movement is routed through
///   the game's <see cref="ZoneService.MoveCard"/> so reanimation ETB
///   triggers fire (CR 603.6a).
///
/// ## Deferred (v1 gaps)
/// - <b>Target selection prompt</b>: both the sacrificed artifact and
///   the reanimated graveyard artifact are auto-picked (first
///   deterministic match). Real "Sacrifice an artifact" + "target
///   artifact card from your graveyard" prompts ship with the
///   agent-driven targeting MVP.
/// - <b>Reveal event</b>: the ETB tutor moves the artifact Library →
///   Graveyard without publishing a reveal event. Same gap as the
///   rest of the tutor surface.
/// - <b>"You may" opt-out</b>: the ETB tutor auto-takes when an
///   eligible artifact exists. A full implementation would prompt
///   the controller including the decline option.
/// - <b>Activate-only-as-a-sorcery</b>: Goblin Engineer's activated
///   ability does NOT have sorcery-speed restriction in printed
///   oracle text — it is an unrestricted activation. No deferral
///   needed here.
/// </summary>
[CardName("Goblin Engineer")]
public static class GoblinEngineerFactory
{
    /// <summary>Goblin Engineer as a game builds it. It registers nothing: the
    /// card's zone binds the enters trigger (CR 603.6), and the activated ability
    /// reads the game it resolves in.</summary>
    public static Creature Create(CardBuildContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return Create(ctx.Owner);
    }

    /// <summary>The printed card and its abilities, with no game.</summary>
    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: "Goblin Engineer",
            manaCost: "{1}{R}",
            power: 1,
            toughness: 2,
            subtypes: new[] { CardSubtype.Goblin, CardSubtype.Artificer });

        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // ETB triggered ability — CR 603.1 / CR 701.19a.
        //   "When Goblin Engineer enters, you may search your library for
        //    an artifact card, then put that card into your graveyard. If
        //    you do, shuffle."
        // v1: deterministic — take the first artifact card in the library.
        // CR 701.20a shuffle is wired via LibraryShuffle (publishes a
        // LibraryShuffledEvent when an EventBus is registered). The
        // reveal-event emission rider is the only outstanding gap (see
        // class xmldoc).
        // Destination is graveyard (NOT hand) — distinguishes from
        // TrinketMageFactory / GoblinMatronFactory.
        // ----------------------------------------------------------------
        var etbEffect = new Effect(
            "Goblin Engineer: tutor an artifact card from library to graveyard",
            () =>
            {
                var pick = owner.Zones.Library.GetCards()
                    .FirstOrDefault(c => CurrentCharacteristics.HasType(c, CardType.Artifact));
                if (pick == null) return; // CR 701.19a — decline / no candidate.

                owner.Zones.Library.RemoveCard(pick);
                owner.Zones.Graveyard.AddCard(pick);
                pick.SetZone(ZoneType.Graveyard);
                // CR 701.20a — shuffle after the search resolves.
                Majik.Core.Zones.LibraryShuffle.ShuffleLibrary(owner, "goblin-engineer");
            });

        var etbTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnEnterBattlefieldSelf(card),
            effects: new IEffect[] { etbEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(etbTrigger);

        // ----------------------------------------------------------------
        // Activated ability — {R}, {T}, Sacrifice an artifact:
        //   Return target artifact card from your graveyard to the
        //   battlefield. CR 113.3b / 608.
        //
        // The sacrifice is a cost (SacrificeFilteredCost below): the
        // controller chooses the artifact as the ability is activated.
        // ----------------------------------------------------------------
        var activatedEffect = new Effect(
            "Goblin Engineer: sacrifice an artifact, reanimate target artifact card from your graveyard",
            async rc =>
            {
                // Reanimation pick — first artifact card in the
                // controller's graveyard. Permanent-only is not required
                // here; CR 110.4 — every artifact card is a permanent
                // card.
                var graveyardArtifact = owner.Zones.Graveyard.GetCards()
                    .FirstOrDefault(c => c is Artifact || CurrentCharacteristics.HasType(c, CardType.Artifact));
                if (graveyardArtifact == null) return; // CR 117.x — no-op.

                // CR 614.12 — the awaited move: a choice made as it enters is asked.
                await Fx.ReturnFromGraveyardToBattlefieldAsync(graveyardArtifact, owner, rc, ResolvingGame.Zones(rc, null))
                    .ConfigureAwait(false);
            });

        // Costs: {R}, {T}, sacrifice an artifact (CR 602.2b).
        var activatedAbility = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[]
            {
                new ManaCostCost("{R}"),
                AdditionalCost.Tap(card),
                // CR 602.2b / 701.21a — the artifact is chosen and sacrificed
                // as the ability is activated (the shared sacrifice choice).
                new SacrificeFilteredCost(p => CurrentCharacteristics.HasType(p, CardType.Artifact), "sacrifice an artifact"),
            },
            effects: new IEffect[] { activatedEffect });

        card.AddAbility(activatedAbility);

        return card;
    }
}
