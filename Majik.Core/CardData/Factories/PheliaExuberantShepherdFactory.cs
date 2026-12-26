using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Phelia, Exuberant Shepherd (Modern Horizons 3,
/// {1}{W}).
///
/// Legendary Creature — Dog 2/2. Oracle text:
///   "Flash
///    Whenever Phelia attacks, exile up to one other target nonland
///    permanent. At the beginning of the next end step, return that card to
///    the battlefield under its owner's control. If it entered under your
///    control, put a +1/+1 counter on Phelia."
///
/// ## Implemented (v1)
/// - 2/2 Legendary Creature — Dog, mana cost {1}{W}.
/// - <b>Flash</b> (CR 702.8).
/// - <b>Attack triggered ability</b> (CR 508.1f / CR 701.13) over
///   <see cref="CreatureAttacksEvent"/> for Phelia. Zero or one target,
///   "up to one other target nonland permanent" (CR 115.1b, 603.3d), checked
///   again as it resolves (CR 608.2b). The exiled card goes to its owner's
///   exile, and a delayed trigger (CR 603.7) returns it at the next end step
///   under its owner's control.
///
/// ## Bouncing into Phelia
/// Phelia is a Modern Horizons 3 "blink piece" — the canonical line is
/// attack with Phelia, exile your own ETB-heavy permanent (Solitude,
/// Ephemerate-target, etc.), and return it at end step for a free
/// re-trigger. v1 supports this because the candidate gatherer permits
/// controller-side permanents (the printed "another target" only excludes
/// Phelia herself, not all controller-side permanents). Heuristic bots
/// score with <see cref="BotIntent.Reanimate"/> + <see cref="BotIntent.Removal"/>:
/// the printed effect is both removal (against opponent perms) and a
/// re-trigger enabler (against own perms). v1 settles for Removal as the
/// primary intent — adequate for the bot's attack ranker.
///
/// ## Deferred (v1 gaps)
/// - <b>The +1/+1 counter</b> and the returned card being a new object
///   (CR 400.7): issue #5551.
/// - <b>Tokens</b>: CR 111.8 — tokens that leave the battlefield cease to
///   exist. The delayed-return trigger defensively skips when
///   <c>target.Zone != ZoneType.Exile</c>, so a token exiled by Phelia
///   then SBA-removed (CR 704.5d) cleanly no-ops the return half. Same
///   posture as <see cref="TouchTheSpiritRealmFactory"/>.
/// - <b>Replacement effects on return</b>: the delayed return uses raw
///   zone moves (Exile.RemoveCard + Battlefield.AddCard), bypassing
///   <see cref="ZoneService"/>. ETB triggers on the returned card don't
///   fire on the shape path. The fully-wired path mirrors Sword of Hearth
///   and Home's <c>ExileThenReturn</c> using
///   <see cref="ZoneServiceRegistry"/> when registered.
/// - <b>"New object" rules</b>: CR 400.7 — the returned card is treated
///   as a new object that's been in play since the return resolves. v1
///   reuses the same <see cref="Card"/> instance; counter / aura
///   identity-sensitive interactions diverge from paper here (same
///   posture as every other exile-then-return effect in the codebase).
/// </summary>
[CardName("Phelia, Exuberant Shepherd")]
public static class PheliaExuberantShepherdFactory
{
    public const string CardName = "Phelia, Exuberant Shepherd";
    public const string PrintedManaCost = "{1}{W}";
    public const int Power = 2;
    public const int Toughness = 2;

    /// <summary>
    /// Construct Phelia with no live TriggerManager wiring. The attack
    /// trigger is attached for shape but is not registered with a bus;
    /// the delayed-return half is skipped silently when no
    /// <see cref="TriggerManager"/> is supplied (matches Touch the Spirit
    /// Realm / Wrenn's Resolve shape-only posture). Suitable for shape /
    /// dispatcher tests.
    /// </summary>
    public static Creature Create(Player owner) =>
        Create(owner, triggers: null);

    /// <summary>
    /// Construct Phelia with optional TriggerManager wiring. When
    /// <paramref name="triggers"/> is supplied the attack trigger is
    /// registered against the bus and the delayed end-step return is
    /// registered after each successful exile.
    /// </summary>
    public static Creature Create(Player owner, TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            supertypes: new[] { CardSupertype.Legendary },
            subtypes: new[] { CardSubtype.Dog });
        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new KeywordAbility("Flash", card, owner)); // CR 702.8 (printed; it has no lifelink)

        // ----------------------------------------------------------------
        // Attack triggered ability — CR 508.1f / CR 701.13 / CR 603.7.
        //   "Whenever Phelia attacks, exile up to one other target nonland
        //    permanent. At the beginning of the next end step, return that
        //    card to the battlefield under its owner's control."
        // ----------------------------------------------------------------
        var attackTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: Triggers.OnAttackSelf(card),
            effects: new IEffect[]
            {
                new Effect($"{CardName}: exile the target; return it at the next end step", ResolveAttackAsync),
            },
            activeZones: new[] { ZoneType.Battlefield },
            targetRequests: new[]
            {
                TargetRequest.For(
                    TargetSpec.Matching(
                        "up to one other target nonland permanent",
                        static view => view.Game.AllPlayers
                            .SelectMany(p => p.Zones.Battlefield.GetCards())
                            .OfType<Permanent>()
                            .Where(p => !ReferenceEquals(p, view.SourceCard))
                            .Where(p => !CurrentCharacteristics.HasType(p, CardType.Land))
                            .Cast<object>()
                            .ToList(),
                        min: 0),
                    BotIntent.Removal),
            });

        card.AddAbility(attackTrigger);
        triggers?.RegisterTriggeredAbility(attackTrigger);

        return card;
    }

    private static async ValueTask ResolveAttackAsync(ResolutionContext rc)
    {
        // CR 608.2b — only a target still legal is here; with none, nothing happens.
        if (rc.ChosenTargets.SelectMany(static slot => slot).OfType<Permanent>().SingleOrDefault()
            is not { Owner: not null } target) return;

        await Fx.MoveToExileAsync(target, rc).ConfigureAwait(false);

        // CR 603.7 — the delayed end-step return.
        if (ResolvingGame.Triggers(rc, null) is not { } triggers) return;

        var resolvedAt = Majik.Core.Game.LogicalClockScope.Current.NextTimestamp();
        var returnEffect = new Effect(
            $"{CardName}: return exiled card at next end step (CR 603.7)",
            // CR 111.8: a token has ceased to exist by now. "Under its owner's control",
            // through the awaited entry so a choice made as it returns is asked (CR 614.12).
            returnRc => target.Zone == ZoneType.Exile && target.Owner is { } returnOwner
                ? Majik.Core.Services.ZoneService.PutOntoBattlefieldAsync(target, returnOwner, returnRc)
                : ValueTask.CompletedTask);

        triggers.RegisterDelayed(new DelayedTriggeredAbility(
            source: rc.Source!,
            controller: rc.Controller,
            about: About.Objects(target),
            condition: new EventTriggerCondition<StepStartedEvent>(
                (e, _) => e.StepType == StepStateType.End && e.Timestamp > resolvedAt),
            effects: new IEffect[] { returnEffect }));
    }
}
