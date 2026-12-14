using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for the instant Chilling Grasp (MTG Madness reprint
/// pool, {2}{U}).
///
/// Oracle text (verified against Scryfall 2026-06-10):
///   "Tap up to two target creatures. Those creatures don't untap during
///    their controller's next untap step.
///    Madness {3}{U} (If you discard this card, discard it into exile.
///    When you do, cast it for its madness cost or put it into your
///    graveyard.)"
///
/// ## Madness — intrinsic, NOT wired here (CR 702.35)
/// Madness works for every catalogued card via
/// <c>Majik.Core/Keywords/MadnessCatalog.cs</c> (name → cost) consulted by
/// the central discard funnel <c>Fx.DiscardCard</c>: a discarded madness
/// card is routed to exile and offered for its madness cost automatically.
/// Chilling Grasp is catalogued at {3}{U}, so the "Madness {3}{U}" line
/// needs no factory code. This factory implements ONLY the spell body.
///
/// ## Implemented (v1)
/// - Instant identity at {2}{U} (blue, mana value 3), built from the embedded
///   JSON def (<c>chilling-grasp.json</c>) via
///   <see cref="CardDefinitionLoader.FromEmbeddedResource(string)"/> +
///   <see cref="CardDefinitionFactory"/>.
/// - <b>"Tap up to two target creatures"</b> — one 0..2 "target creature"
///   request (CR 601.2c — "up to two"), mirroring the multi-target shape of
///   <see cref="AbandonReasonFactory"/>. On resolution each chosen target
///   that is still a Creature on the battlefield (CR 608.2b) is tapped
///   (CR 701.20).
/// - <b>"don't untap during their controller's next untap step"</b> — each
///   creature doesn't untap during its own controller's next untap step
///   (<see cref="UntapStepRestrictions.SkipItsControllersNextUntapStep"/>,
///   CR 502.3, 611.2b), which the untap step itself ends.
/// - <b>CR 608.2b guards</b>: each chosen target is resolved independently and
///   dropped if it is not a Creature on the battlefield; remaining legal
///   targets still resolve. An already-tapped creature is held all the same.
/// </summary>
[CardName("Chilling Grasp")]
public static class ChillingGraspFactory
{
    public const string CardName = "Chilling Grasp";
    public const string Slug = "chilling-grasp";
    public const string PrintedManaCost = "{2}{U}";

    /// <summary>
    /// Build Chilling Grasp as an Instant from the embedded JSON def, with
    /// owner / controller wired. Suitable for identity / shape / dispatcher
    /// tests.
    /// </summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var def = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var card = (Instant)CardDefinitionFactory.Build(def, owner);
        return card;
    }

    /// <summary>
    /// Build the resolve-time <see cref="SpellDefinition"/> for Chilling Grasp.
    ///
    /// One 0..2 "target creature" request (CR 601.2c — "up to two"). On
    /// resolution each chosen target still a Creature on the battlefield
    /// (CR 608.2b) is tapped (CR 701.21a) and doesn't untap during its
    /// controller's next untap step
    /// (<see cref="UntapStepRestrictions.SkipItsControllersNextUntapStep"/>,
    /// CR 502.3, 611.2b).
    /// </summary>
    /// <param name="targetResolver">Maps each agent-supplied raw target token
    /// to the live engine object. Pass <c>o =&gt; o</c> for tests.</param>
    public static SpellDefinition BuildDefinition(Func<object, object> targetResolver)
    {
        ArgumentNullException.ThrowIfNull(targetResolver);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: new[]
            {
                TargetRequest.For(TargetSpec.Target("up to two target creatures", min: 0, max: 2), BotIntent.Removal),
            },
            EffectFactory: chosen =>
            {
                var rawTargets = chosen.Targets[0];
                return new IEffect[]
                {
                    new Effect(
                        $"{CardName}: tap up to two target creatures; they skip their controller's next untap step",
                        () =>
                        {
                            foreach (var token in rawTargets)
                            {
                                Resolve(targetResolver(token), chosen.Caster);
                            }
                        }),
                };
            });
    }

    // -------------------------------------------------------------------------
    // Resolution body — per target (CR 608.2b / 701.21a / 502.3)
    // -------------------------------------------------------------------------

    private static void Resolve(object resolved, Player? caster)
    {
        // CR 608.2b — illegal target: only Creatures still on the battlefield
        // are affected; everything else is a clean no-op.
        if (resolved is not Creature target) return;

        // "Tap ... Those creatures don't untap during their controller's next
        // untap step": each in its own controller's step.
        UntapStepRestrictions.TapAndSkipNextUntapStep(target, caster);
    }
}
