using System.Linq;
using System.Threading.Tasks;
using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Hired Claw (Outlaws of Thunder Junction, {R}).
///
/// Creature — Lizard Mercenary 1/1. Oracle text (verified against Scryfall):
///   "Whenever you attack with one or more Lizards, this creature deals
///    1 damage to target opponent.
///    {1}{R}: Put a +1/+1 counter on this creature. Activate only if an
///    opponent lost life this turn and only once each turn."
///
/// The base shape (name, Creature, Lizard + Mercenary subtypes, {R}, 1/1)
/// is materialised from the embedded JSON definition (<c>hired-claw.json</c>)
/// via <see cref="CardDefinitionLoader.FromEmbeddedResource"/> +
/// <see cref="CardDefinitionFactory.Build"/>. The attack trigger and the
/// gated +1/+1-counter activated ability are layered on here — the JSON
/// <c>AbilityDefinition</c> schema doesn't express either shape (same
/// posture as <see cref="EmberheartChallengerFactory"/>).
///
/// ## Implemented (v1)
/// - 1/1 Creature — Lizard Mercenary at printed cost {R}, owner/controller
///   wired.
/// - <b>Attack-with-Lizards trigger (CR 603.1 / CR 508.1f)</b>: an
///   <see cref="EventTriggerCondition{TEvent}"/> over
///   <see cref="AttackersDeclaredEvent"/> that fires once per declare-attackers
///   step when the controller is the attacking player AND at least one declared
///   attacker is a Lizard (CR 700.2 — "one or more" satisfies on a count of
///   one or more; Hired Claw itself is a Lizard, so attacking with it alone
///   counts). On resolution it deals 1 damage to a target opponent
///   (CR 119.3) via <see cref="Fx.DealDamage"/>. Same attack-trigger + 1..1
///   "target opponent" shape as <see cref="SoaringThoughtThiefFactory"/>;
///   same damage-to-opponent primitive as
///   <see cref="ElectrostaticFieldFactory"/>.
/// - <b>{1}{R}: Put a +1/+1 counter on this creature (CR 602.1 / 121.1)</b>:
///   a standard <see cref="ActivatedAbility"/> with a single
///   <see cref="ManaCostCost"/> and a resolve body that routes through
///   <see cref="CountersService.Add"/> (so Hardened Scales / Doubling Season
///   replacements and the post-commit <see cref="CounterAddedEvent"/> apply).
///   * <b>"Activate only if an opponent lost life this turn" (CR 602.5c)</b>
///     — modelled as the ability's CONTEXT-AWARE <c>canActivateCheckCtx</c>
///     gate: true iff some opponent's <see cref="Player.LifeLostThisTurn"/> is
///     &gt; 0. The opponent set is read live off the
///     <see cref="Majik.Core.Game.GameContext.Opponents"/> the engine threads
///     into the activation-legality check (the bot's <c>LegalActionEnumerator</c>
///     and the live driver both supply a GameContext), so the gate WORKS on the
///     production routed build — unlike the old build-time <c>opponentResolver</c>,
///     which was null on prod and made the ability permanently un-activatable.
///   * <b>"only once each turn" (CR 602.5b)</b> —
///     <see cref="ActivatedAbility.OnceEachTurn"/>.
///
/// ## Deferred (v1 gaps)
/// - <b>Trigger-on-stack targeting</b>: the attack trigger's target opponent
///   is honoured from <see cref="TriggeredAbility.ChosenTargets"/> when the
///   trigger was dispatched with one (the prod async trigger-drain prompts the
///   controller's agent), else the first opponent off the live
///   <see cref="ContextOpponents.Of"/> at resolution (CR 102.1) — no captured
///   resolver, so it is never inert on prod.
/// </summary>
[CardName("Hired Claw")]
public static class HiredClawFactory
{
    public const string CardName = "Hired Claw";
    public const string Slug = "hired-claw";
    public const int DamageAmount = 1;

    /// <summary>CR 121.1 — counters added per activation.</summary>
    public const int CounterAmount = 1;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        // Base shape from the embedded JSON definition (name, Creature,
        // Lizard + Mercenary subtypes, {R}, 1/1). The JSON carries no
        // abilities — both are layered on below.
        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Creature)CardDefinitionFactory.Build(definition, owner);

        BuildAttackTrigger(card, owner);
        BuildCounterAbility(card, owner);

        return card;
    }

    // --- Attack-with-Lizards trigger (CR 508.3) ----------------------------

    // The line as the trigger product reads it (#350947785): "you" is the ability's controller as it triggers.
    private static void BuildAttackTrigger(Permanent card, Player owner)
    {
        var trigger = new TriggeredAbilityDef(
            new TriggerDef.PlayerAttacks(ObjectFilter.Is(CardSubtype.Lizard)),
            new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(DamageAmount))
                { PrintedSource = "this creature" },
            Seq.Of(TargetSpec.Opponent()));
        card.AddAbility(trigger.Build(card, owner));
    }


    // --- {1}{R}: +1/+1 counter (CR 602.1 / 121.1 / 602.5c / 602.5e) --------

    private static void BuildCounterAbility(Permanent card, Player owner)
    {
        // CR 602.5b — "Activate only if an opponent lost life this turn": a
        // context-aware gate, so the opponent set is read off the live game.
        static bool CanActivate(Majik.Core.Game.GameContext ctx) =>
            ctx.Opponents.Any(o => o.LifeLostThisTurn > 0);

        // CR 121.1 — "Put a +1/+1 counter on this creature." Routes through
        // CountersService.Add so replacements (Hardened Scales / Doubling
        // Season — CR 614) rewrite the count and the post-commit
        // CounterAddedEvent publishes.
        var counterEffect = Effect.WithContext(
            $"{CardName}: put a +1/+1 counter on this creature",
            rc =>
            {
                CountersService.Add(
                    card,
                    CounterType.PlusOnePlusOne,
                    CounterAmount,
                    ResolvingGame.Replacements(rc, null),
                    ResolvingGame.EventBus(rc, null));
            });

        var counterAbility = new ActivatedAbility(
            source: card,
            controller: owner,
            costs: new ICost[] { new ManaCostCost("{1}{R}") },
            effects: new IEffect[] { counterEffect },
            canActivateCheckCtx: CanActivate)
        {
            OnceEachTurn = true,
        };

        card.AddAbility(counterAbility);
    }
}
