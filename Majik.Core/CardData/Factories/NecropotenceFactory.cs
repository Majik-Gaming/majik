using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Necropotence (Ice Age — Modern-format defining
/// black draw-engine enchantment). Oracle text:
///
///   Enchantment — {B}{B}{B}
///   "Skip your draw step.
///    Whenever you discard a card, exile that card.
///    Pay 1 life: Exile the top card of your library face down. Put that
///    card into your hand at the beginning of your next end step."
///
/// ## Implemented (v1)
/// - Card identity: Enchantment, {B}{B}{B}, owner/controller.
/// - <b>Static "skip your draw step"</b>: wired against
///   <see cref="SkipDrawRegistry"/> when the registry-aware overload is
///   used. <see cref="Game.TurnDriver"/> consults the registry before
///   drawing the active player's draw-step card and suppresses it while
///   any registered predicate matches (CR 117.5 / 614.12). The skip
///   predicate is gated on Necropotence being on the battlefield, so a
///   bounced/destroyed Necropotence mid-turn stops skipping immediately.
///   The skip is registered eagerly at card-build time and must be
///   unregistered by the caller when Necropotence leaves the battlefield
///   (the returned cleanup <see cref="IDisposable"/> handles that).
/// - <b>"Whenever you discard a card, exile that card from your graveyard"</b>:
///   a trigger on the discard itself (<see cref="Triggers.YouDiscard"/>,
///   CR 701.9a). The card goes to the graveyard first; on resolution it is
///   exiled if it is still that object there (CR 400.7). A card madness sends
///   to exile keeps its window (CR 702.35a).
/// - <b>Activated ability — Pay 1 life: exile top of library + delayed
///   end-step draw</b>: cost is <see cref="AdditionalCost.PayLife"/>(1);
///   effect moves the top of the controller's library into exile and
///   registers a <see cref="DelayedTriggeredAbility"/> on the supplied
///   <see cref="TriggerManager"/> that fires on the next
///   <see cref="StepStartedEvent"/> of type
///   <see cref="StepStateType.End"/> and puts the exiled card into the
///   controller's hand (CR 603.7). Each activation registers its own
///   delayed trigger, so multiple activations stack — the
///   TriggerManager auto-unregisters each one after firing.
///
/// ## Deferred (v1 gaps)
/// - <b>Face-down exile</b>: the engine has no per-card face-down flag
///   yet. The exiled card is exile-face-up here, which is observable
///   only by other "look at exile" effects (none in v1) — game-state
///   visible behaviour is correct.
/// - <b>Strict "at the beginning of your next end step"</b>: CR 500.4 —
///   the trigger fires on the FIRST End StepStartedEvent after the
///   activation. v1 matches by timestamp (event.Timestamp &gt;
///   activatedAt) so an activation during End-step priority does not
///   self-fire. Multi-player turn-skipping semantics inherited from
///   <see cref="MishrasBaubleFactory"/> — first matching end step wins.
/// - <b>Lifecycle auto-cleanup</b>: the skip-draw predicate reads where the
///   card is, so it needs no unregistering; the returned cleanup
///   <see cref="IDisposable"/> removes it for tests.
/// </summary>
[CardName("Necropotence")]
public static class NecropotenceFactory
{
    public const string CardName = "Necropotence";

    /// <summary>
    /// Construct Necropotence with no trigger wiring — the card shape
    /// (Enchantment, mana cost, owner, three abilities). Suitable for shape
    /// tests / the dispatcher path.
    /// </summary>
    public static Enchantment Create(Player owner) =>
        Create(owner, triggerManager: null).Card;

    /// <summary>
    /// Construct Necropotence registering its discard trigger on
    /// <paramref name="triggerManager"/> when supplied. The returned
    /// <see cref="NecropotenceWiring.Cleanup"/> disposable removes the
    /// skip-draw predicate.
    /// </summary>
    public static NecropotenceWiring Create(
        Player owner,
        TriggerManager? triggerManager)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Enchantment(CardName, "{B}{B}{B}");
        Permanent abilitySource = card;
        card.SetOwner(owner);
        card.SetController(owner);

        // -----------------------------------------------------------------
        // Static — "Skip your draw step."
        //
        // Registered via SkipDrawRegistry; consulted by TurnDriver before
        // performing the normal draw-step draw. The predicate gates on
        // Necropotence's zone so a bounced enchantment stops skipping
        // immediately (CR 614.12 — replacement effects function only while
        // their source is on the battlefield).
        // -----------------------------------------------------------------
        var skipToken = new object();
        SkipDrawRegistry.AddSkip(skipToken, p =>
            ReferenceEquals(p, abilitySource.Controller) && abilitySource.Zone == ZoneType.Battlefield);

        // Surface a static-ability marker on the card for shape inspection.
        card.AddAbility(new StaticAbility(
            source: card,
            controller: owner,
            description: "Skip your draw step.",
            isActiveCheck: () => abilitySource.Zone == ZoneType.Battlefield,
            applyEffect: null));

        // -----------------------------------------------------------------
        // "Whenever you discard a card, exile that card from your graveyard."
        // CR 603.2, 701.9a.
        // -----------------------------------------------------------------
        var discardTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.YouDiscard(),
            effects: new IEffect[]
            {
                new Effect(
                    "Necropotence: exile the discarded card from your graveyard",
                    static async rc =>
                    {
                        // CR 400.7 — the object the discard put there.
                        if (rc.TriggeringObject is { Card: var discarded }
                            && rc.TriggeringCardHasStayedIn(discarded, ZoneType.Graveyard))
                            await Fx.MoveToExileAsync(discarded, rc).ConfigureAwait(false);
                    }),
            },
            activeZones: new[] { ZoneType.Battlefield });
        card.AddAbility(discardTrigger);
        triggerManager?.RegisterTriggeredAbility(discardTrigger);

        // -----------------------------------------------------------------
        // Activated — "Pay 1 life: Exile the top card of your library face
        //              down. Put that card into your hand at the beginning
        //              of your next end step."
        //
        // CR 605 — not a mana ability. The effect exiles the top of the
        // controller's library and registers a one-shot
        // DelayedTriggeredAbility that fires on the next End-step
        // StepStartedEvent and returns the exiled card to hand. Each
        // activation registers an independent delayed trigger, so
        // multiple activations stack and each resolves at the same end
        // step (CR 603.7d — delayed triggers each fire once and
        // auto-unregister).
        //
        // -----------------------------------------------------------------
        var activated = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[]
            {
                AdditionalCost.PayLife(1),
            },
            effects: new IEffect[]
            {
                Effect.WithContext(
                    "Necropotence: exile top of library + queue delayed end-step return-to-hand",
                    rc =>
                    {
                        var triggerManagerInPlay = ResolvingGame.Triggers(rc, triggerManager);
                        // CR 113.7a, 603.6a — the ability resolves even if its source has left the battlefield.

                        var top = owner.Zones.Library.GetCards().FirstOrDefault();
                        if (top == null)
                        {
                            // Empty library — SBA loss handled elsewhere (CR
                            // 704.5b). No card to exile; no delayed trigger
                            // to register.
                            return;
                        }

                        owner.Zones.Library.RemoveCard(top);
                        owner.Zones.Exile.AddCard(top);
                        top.SetZone(ZoneType.Exile);
                        // CR 406.3 — "Exile the top card of your library face
                        // down": no effect lets anyone look at it.
                        (top as Card)?.MarkExiledFaceDown(System.Array.Empty<Player>());

                        if (triggerManagerInPlay == null)
                        {
                            // No registry — caller opted out of the delayed
                            // return-to-hand. The card stays in exile.
                            return;
                        }

                        var activatedAt = Majik.Core.Game.LogicalClockScope.Current.NextTimestamp();
                        var exiledCard = top;
                        var returnEffect = new Effect(
                            "Necropotence: put exiled card into hand (delayed end step)",
                            () =>
                            {
                                if (exiledCard.Zone != ZoneType.Exile) return;
                                owner.Zones.Exile.RemoveCard(exiledCard);
                                owner.Zones.Hand.AddCard(exiledCard);
                                exiledCard.SetZone(ZoneType.Hand);
                            });

                        var delayed = new DelayedTriggeredAbility(
                            source: abilitySource,
                            controller: owner,
                            about: About.Objects(exiledCard),
                            condition: new EventTriggerCondition<StepStartedEvent>(
                                (e, _) => e.StepType == StepStateType.End
                                          && e.Timestamp > activatedAt),
                            effects: new IEffect[] { returnEffect });

                        triggerManagerInPlay.RegisterDelayed(delayed);
                    }),
            });

        card.AddAbility(activated);

        return new NecropotenceWiring(card, new NecropotenceCleanup(skipToken));
    }
}

/// <summary>
/// Bundle of the handles returned by
/// <see cref="NecropotenceFactory.Create(Player, TriggerManager?)"/>.
/// <see cref="Cleanup"/> removes the skip-draw predicate on dispose.
/// </summary>
public sealed record NecropotenceWiring(
    Enchantment Card,
    IDisposable Cleanup);

/// <summary>
/// Disposable cleanup handle: removes the skip-draw predicate from
/// <see cref="SkipDrawRegistry"/>. Idempotent.
/// </summary>
internal sealed class NecropotenceCleanup : IDisposable
{
    private readonly object _skipToken;
    private bool _disposed;

    public NecropotenceCleanup(object skipToken) =>
        _skipToken = skipToken ?? throw new ArgumentNullException(nameof(skipToken));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SkipDrawRegistry.RemoveSkip(_skipToken);
    }
}
