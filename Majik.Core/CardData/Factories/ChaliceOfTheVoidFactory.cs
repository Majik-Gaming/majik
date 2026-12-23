using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardData;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Spells;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Chalice of the Void (Mirrodin, {X}{X}).
///
/// Artifact. Oracle text:
///   "Chalice of the Void enters the battlefield with X charge counters
///    on it."
///   "Whenever a player casts a spell with mana value equal to the number
///    of charge counters on Chalice of the Void, counter that spell."
///
/// ## Implemented (v1)
/// - Artifact {X}{X} with owner/controller wired.
/// - #4050 — the counters it enters with are a replacement (CR 122.6, 614.1c)
///   that EntersWithCountersBinder registers from the oracle text: it enters
///   with them, and no player gets priority while it has none.
/// - <b>Counter-spell triggered ability</b> (CR 603.2, CR 701.5):
///   on every <see cref="SpellCastEvent"/>, if the cast spell's mana
///   value equals the current charge-counter count on Chalice, the
///   trigger queues a counter for that spell. On resolution, the
///   queued spell is removed from the stack (when a
///   <see cref="Majik.Core.Stack.Stack"/> is supplied) and moved to
///   its owner's graveyard.
///   Symmetric — counters BOTH players' spells, including Chalice's
///   controller's own. Chalice's own cast does not trigger itself
///   because Chalice has no charge counters at SpellCastEvent time
///   (it is still on the stack, not on the battlefield).
///
/// ## Notes on mana-value comparison (CR 202.3b)
/// "Mana value of a spell with {X}" is computed as the printed mana
/// value plus the chosen X. The engine collapses {X}{X} into a single
/// generic-X cost, so a Chalice cast for <c>X=2</c> reports MV = 2 in
/// the trigger comparison (matching the engine's overall X handling).
/// This is consistent with how the cost is paid (printed + X via
/// <see cref="Majik.Core.ValueObjects.ManaCost.AddGenericCost"/>) and
/// is what other spell-MV consumers (Up the Beanstalk, Force of
/// Negation) already see.
/// </summary>
[CardName("Chalice of the Void")]
public static class ChaliceOfTheVoidFactory
{
    /// <summary>
    /// Construct Chalice of the Void with no live runtime wiring. Both
    /// triggered abilities are attached to the card shape; neither is
    /// registered with a <see cref="TriggerManager"/>, and the counter
    /// effect reads the live stack off the resolution context. This is the
    /// overload <see cref="NamedCardFactory"/> dispatches to, so it is the
    /// one real games use.
    /// </summary>
    public static Artifact Create(Player owner) =>
        Create(owner, stack: null, triggers: null);

    /// <summary>
    /// Construct Chalice of the Void with optional runtime services.
    /// When <paramref name="triggers"/> is supplied both the ETB
    /// counter-placement trigger and the cast-spell counter trigger are
    /// registered; when <paramref name="stack"/> is supplied the
    /// counter effect routes through
    /// <see cref="OracleSpellBinder.RemoveFromStack"/> so the resolver
    /// no longer sees the countered spell.
    /// </summary>
    public static Artifact Create(
        Player owner,
        Majik.Core.Stack.Stack? stack,
        TriggerManager? triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Artifact("Chalice of the Void", "{X}{X}");
        Permanent abilitySource = card;
        card.SetOwner(owner);
        card.SetController(owner);

        // #4050 — "Chalice of the Void enters the battlefield with X charge counters on it." is a replacement (CR 122.6, 614.1c), registered
        // from the oracle text by EntersWithCountersBinder: it enters with the
        // counters, no trigger, no window in which it has none.

        // "Whenever a player casts a spell with mana value equal to the number of charge
        // counters on this artifact, counter that spell" (CR 603.2, 701.6a). Each firing
        // keeps its own spell, so two waiting triggers cannot swap them.
        var castCondition = new EventTriggerCondition<SpellCastEvent>((e, ability) =>
        {
            // CR 202.3b — printed mv + the X announced for the spell.
            var manaValue = Majik.Core.Rules.SpellManaValue.Of(e.Spell);

            if (manaValue != abilitySource.Counters.Count(CounterType.Charge))
            {
                return false;
            }

            if (e.Spell.Card is Card cast) (ability as TriggeredAbility)?.SetTriggeringObject(cast);
            return true;
        });

        var counterEffect = new Effect(
            "Chalice of the Void — counter the triggering spell (CR 701.5)",
            ctx =>
            {
                // CR 608.2b, 400.7: a spell already gone from the stack is left alone.
                if (ctx.TriggeringObject is not { } named || !named.HasStayedIn(ZoneType.Stack))
                    return ValueTask.CompletedTask;

                // The factory is built without a stack: read the live game's (#3554).
                var liveStack = OracleSpellBinder.LiveStack(ResolvingGame.Stack(ctx, stack), ctx, "Chalice of the Void");
                var spell = liveStack?.GetAll().OfType<ISpell>().FirstOrDefault(on => ReferenceEquals(on.Card, named.Card));
                if (spell != null) OracleSpellBinder.CounterSpell(liveStack!, spell);
                return ValueTask.CompletedTask;
            });

        var castTrigger = new TriggeredAbility(
            source: card,
            controller: owner,
            condition: castCondition,
            effects: new IEffect[] { counterEffect },
            activeZones: new[] { ZoneType.Battlefield });

        card.AddAbility(castTrigger);
        triggers?.RegisterTriggeredAbility(castTrigger);

        return card;
    }
}
