using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Mystical Dispute (Throne of Eldraine, {2}{U}).
///
/// Instant. Oracle text:
///   "This spell costs {2} less to cast if it targets a blue spell.
///    Counter target spell unless its controller pays {3}."
///
/// ## Implemented (v1)
/// - Instant shape, mana cost {2}{U}, blue.
/// - <b>Cost reduction (CR 601.2f)</b>: a <see cref="CostModifierDef"/> with a
///   <see cref="CostTargetPrice"/>, as the generated cards have it.
/// - <b>Counter unless pay {3}</b>: <see cref="BuildSpellDefinition"/> declares
///   one 1..1 "target spell" <see cref="TargetRequest"/>. At resolution the
///   target's controller is auto-prompted via <see cref="Player.PayMana"/>
///   for {3}; if they can pay, the counter no-ops (CR 118.4). Otherwise the
///   spell is removed from the stack via
///   <see cref="OracleSpellBinder.RemoveFromStack"/> and moved to graveyard
///   (CR 701.5).
///
/// ## Deferred (v1 gaps)
/// - <b>Agent prompt for "pay {3}?"</b> — same auto-pay posture as Daze /
///   Mana Leak / Cursecatcher. Real "would you like to pay?" choice is
///   queued behind a future agent-prompt surface.
/// </summary>
[CardName("Mystical Dispute")]
public static class MysticalDisputeFactory
{
    public const string CardName = "Mystical Dispute";
    public const string PrintedManaCost = "{2}{U}";

    /// <summary>
    /// Cost reduction granted when Mystical Dispute targets a blue spell
    /// (CR 117.7). Exposed as a constant for tests / mirror docs.
    /// </summary>
    public const int BlueTargetGenericReduction = 2;

    /// <summary>
    /// Construct Mystical Dispute as an Instant card with owner / controller
    /// wired + the target-conditional cost-reduction ability attached. The
    /// resolve-time SpellDefinition (counter-unless-pay-{3}) is built on
    /// demand via <see cref="BuildSpellDefinition"/> — mirrors the shape of
    /// Mana Leak / Negate.
    /// </summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Instant(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);

        // CR 601.2f: "This spell costs {2} less to cast if it targets a blue spell."
        card.AddAbility(new CostModifierAbility(new CostModifierDef(ModifierLifetime.ThisSpell, AffectedCaster.Controller,
            CostCondition.Always, CostOperation.Reduce, BlueTargetGenericReduction)
        {
            Targets = new CostTargetPrice(new TargetSpec(Selector.Spells(ObjectFilter.Is(ManaColor.Blue)), 1, 1, TargetRules.None)),
        }));

        return card;
    }

    /// <summary>
    /// Build the "counter target spell unless its controller pays {N}" (the printed amount)
    /// SpellDefinition. Mirrors Mana Leak
    /// with N=3. CR 608.2b — illegal target at resolution is handled by the
    /// pre-resolve target-legality check; this body assumes the resolved
    /// target is still a live <see cref="ISpell"/>.
    /// </summary>
    /// <param name="targetResolver">Resolves the raw target token chosen by
    /// the caster to a live engine object (typically pass-through in tests;
    /// production callers route via a TargetResolver service).</param>
    /// <param name="stack">Active stack; required to remove the countered
    /// spell. Null in pure-shape tests; the effect becomes a no-op.</param>
    public static SpellDefinition BuildSpellDefinition(
        Func<object, object> targetResolver,
        Majik.Core.Stack.Stack? stack,
        int? unlessPay = null)
    {
        // The amount is the printed one (CR 118.12), read from the text (#3952).
        var amount = unlessPay ?? Majik.Core.CardData.SpellTemplates.Templates.Counter.CounterUnlessPayTemplate.PrintedAmountOf(CardName);
        ArgumentNullException.ThrowIfNull(targetResolver);

        var unlessCost = ManaCost.Zero.AddGenericCost(amount);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: new[]
            {
                TargetRequest.For(TargetSpec.Spell()),
            },
            EffectFactory: p =>
            {
                var raw = p.Targets[0][0];
                var resolved = targetResolver(raw);
                return new IEffect[]
                {
                    new Effect(
                        $"Mystical Dispute — counter target spell unless its controller pays {{{amount}}}",
                        async rc =>
                        {
                            if (stack == null || resolved is not ISpell spell) return;

                            // CR 118.4 — target's controller may pay {3} to
                            // prevent the counter. v1 auto-pays when able
                            // (same posture as Mana Leak / Cursecatcher /
                            // Daze).
                            if (await Majik.Core.Primitives.PayUnlessCounterRider.TryPayUnlessAsync(spell, unlessCost, rc))
                            {
                                return;
                            }

                            // CR 701.5 — counter the spell: remove from
                            // stack, move card to graveyard.
                            OracleSpellBinder.CounterSpell(stack, spell);
                        }),
                };
            });
    }

    /// <summary>
    /// The live cast path's definition (<see cref="Majik.Core.CardData.NamedSpellDefinitions"/>):
    /// definition-first, so no counter template binds this card in part (#3952).
    /// The target's controller is asked to pay through the shared resolution
    /// payment (CR 118.3, 605.3a).
    /// </summary>
    public static SpellDefinition Definition(Majik.Core.CardData.SpellTemplates.SpellBindContext ctx) =>
        BuildSpellDefinition(ctx.Resolver, ctx.Stack, Majik.Core.CardData.SpellTemplates.Templates.Counter.CounterUnlessPayTemplate.PrintedAmount(ctx.Text));
}
