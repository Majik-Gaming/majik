using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Vexing Bauble (Modern Horizons 3, {1}).
///
/// Artifact. Oracle text:
///   "Whenever a player casts a spell, if no mana was spent to cast it,
///    counter that spell."
///   "{1}, {T}, Sacrifice this artifact: Draw a card."
///
/// ## Implementation
///
/// - <see cref="Artifact"/> {1} — vanilla card shape, owner / controller
///   wired.
/// - <b>Free-spell counter (CR 603.1 / CR 118)</b> — a
///   <see cref="TriggeredAbility"/> over <see cref="SpellCastEvent"/> gated
///   on <see cref="Majik.Core.Spells.Spell.WasFreeCast"/> (the "no mana was
///   spent to cast it" sentinel stamped by
///   <see cref="Majik.Core.Game.SpellCastFlow"/> when the collapsed total
///   cost — printed + alt-cost + cost reductions + +X + Delve — is
///   <see cref="Majik.Core.ValueObjects.ManaCost.IsZero"/>). Unlike
///   <see cref="BoromirWardenOfTheTowerFactory"/> ("Whenever an <em>opponent</em>
///   casts") this trigger watches <em>every</em> player including the
///   controller (CR 102 — "a player"), so there is NO controller exemption
///   gate. Resolution counters the captured spell via
///   <see cref="Majik.Core.Primitives.Fx.Counter"/> against the live stack.
///   Mirrors Boromir's free-spell counter shape exactly, minus the
///   opponent filter.
/// - <b>{1}, {T}, Sacrifice this artifact: Draw a card (CR 602)</b> — an
///   <see cref="ActivatedAbility"/> bound from <see cref="ArtifactSacrificeDraw"/>: the three
///   costs are paid as it is activated (CR 602.2b applying 601.2h), once, and resolving only
///   draws a card for the player who controls the ability (CR 109.5, 121.2); the artifact is not
///   moved again as it resolves (CR 400.7, 707.10). Empty library is a silent no-op; SBAs
///   (CR 704.5b / CR 120.3) handle the loss condition.
///
/// ## Wiring overloads
///
/// - <see cref="Create(Player)"/> — card shape only. Both abilities are
///   attached for structural observability; the counter trigger is NOT
///   registered with any service (it no-ops without a stack). Suitable for
///   dispatcher / shape tests.
/// - <see cref="Create(Player, TriggerManager?, Majik.Core.Stack.Stack?)"/>
///   — fully wired: registers the free-spell counter trigger so every
///   player's free cast drives it automatically, and threads the live stack
///   so the counter effect can remove the spell (CR 701.5).
/// </summary>
[CardName("Vexing Bauble")]
public static class VexingBaubleFactory
{
    public const string CardName = "Vexing Bauble";
    public const string PrintedManaCost = "{1}";

    /// <summary>
    /// Construct Vexing Bauble with no live wiring. Both abilities are
    /// attached to the card shape for structural observability; the counter
    /// trigger is not registered with a trigger manager. Suitable for
    /// dispatcher / structural tests.
    /// </summary>
    public static Artifact Create(Player owner) =>
        Create(owner, triggers: null, stack: null);

    /// <summary>
    /// Effects-aware overload the <b>production</b> <c>GameFacade</c> routed
    /// build dispatches to (the source generator recognises
    /// <c>Create(Player, ContinuousEffectsService)</c> as the effects-aware
    /// overload — see <see cref="FestivalCrasherFactory"/>). The self-sacrifice
    /// is paid as a cost and the game publishes its
    /// <see cref="PermanentSacrificedEvent"/> (CR 701.21a). The free-spell
    /// counter trigger + live stack still wire through the three-arg overload
    /// (separate wiring).
    /// </summary>
    public static Artifact Create(Player owner, ContinuousEffectsService? effects) =>
        Create(owner, triggers: null, stack: null);

    /// <summary>
    /// Construct Vexing Bauble with optional runtime services.
    /// </summary>
    /// <param name="owner">Card owner / initial controller.</param>
    /// <param name="triggers">When supplied, the free-spell counter trigger
    /// is registered so any player's free cast drives it automatically.</param>
    /// <param name="stack">The live stack — required for the counter effect
    /// to remove the free spell (CR 701.5). Without it the counter trigger
    /// fires but no-ops.</param>
    public static Artifact Create(
        Player owner,
        TriggerManager? triggers,
        Majik.Core.Stack.Stack? stack)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var bauble = new Artifact(CardName, PrintedManaCost);
        bauble.SetOwner(owner);
        bauble.SetController(owner);

        // ----------------------------------------------------------------
        // Free-spell counter — CR 603.1 / CR 118.
        //   "Whenever a player casts a spell, if no mana was spent to cast
        //    it, counter that spell."
        // Gated solely on the spell's WasFreeCast sentinel. "A player" =
        // every player (CR 102), so — unlike Boromir's "an opponent" —
        // there is NO controller exemption: the Bauble counters its own
        // controller's free casts too. The captured spell is countered at
        // resolution via Fx.Counter against the live stack.
        // ----------------------------------------------------------------
        Majik.Core.Spells.ISpell? capturedFreeSpell = null;

        var counterCondition = new EventTriggerCondition<SpellCastEvent>((e, _) =>
        {
            if (e.Spell is not Majik.Core.Spells.Spell s) return false;
            if (!s.WasFreeCast) return false;
            capturedFreeSpell = s;
            return true;
        });

        var counterEffect = Effect.WithContext(
            $"{CardName}: counter the free spell",
            rc =>
            {
                var stackInPlay = ResolvingGame.Stack(rc, stack);
                var spell = capturedFreeSpell;
                capturedFreeSpell = null;
                if (spell == null || stackInPlay == null) return;
                Majik.Core.Primitives.Fx.Counter(stackInPlay, spell);
            });

        var counterTrigger = new TriggeredAbility(
            source: bauble,
            controller: owner,
            condition: counterCondition,
            effects: new IEffect[] { counterEffect },
            activeZones: new[] { ZoneType.Battlefield });

        bauble.AddAbility(counterTrigger);
        triggers?.RegisterTriggeredAbility(counterTrigger);

        // ----------------------------------------------------------------
        // {1}, {T}, Sacrifice this artifact: Draw a card.
        // CR 602.2b, 601.2h — the costs are paid as the ability is activated, once; the ability
        // resolves on its own (CR 113.7a) and only draws, for its controller (CR 109.5).
        // ----------------------------------------------------------------
        bauble.AddAbility(ArtifactSacrificeDraw.Bind(
            bauble, owner, new CostDef.Mana("{1}"), new CostDef.TapSelf(), new CostDef.SacrificeSelf("this artifact"), 1,
            "{1}, {T}, Sacrifice this artifact: Draw a card."));

        return bauble;
    }
}
