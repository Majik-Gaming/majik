using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Tendrils of Agony (Scourge, {2}{B}{B}).
///
/// Sorcery. Oracle text:
///   "Target player loses 2 life and you gain 2 life.
///    Storm (When you cast this spell, copy it for each spell cast before
///    it this turn. You may choose new targets for the copies.)"
///
/// ## Implemented (v1)
/// - Sorcery {2}{B}{B} (Black) card shape with owner / controller wired.
/// - <b>Life swing</b> — <see cref="BuildDefinition"/> declares a single
///   "target player" <see cref="TargetRequest"/> (either player, its caster
///   too: CR 115.1) and on resolve the chosen player loses 2 life and the
///   controller gains 2 life. An illegal target (resolver returns a
///   non-Player) no-ops per CR 608.2b.
/// - <b>Storm (CR 702.40a)</b> — <see cref="StormHelper.Build"/>: one copy for
///   each other spell cast before it this turn, by any player; the copies'
///   controller may choose new targets for them (CR 707.10c).
/// </summary>
[CardName("Tendrils of Agony")]
public static class TendrilsOfAgonyFactory
{
    public const string CardName = "Tendrils of Agony";
    public const string PrintedManaCost = "{2}{B}{B}";
    public const int LifeSwing = 2;

    /// <summary>
    /// Tendrils of Agony as a Sorcery card with its storm trigger.
    /// </summary>
    public static Sorcery Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Sorcery(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(StormHelper.Build(card, owner));

        return card;
    }

    /// <summary>
    /// <see cref="Create(Player)"/> with the storm trigger registered on
    /// <paramref name="triggers"/>.
    /// </summary>
    public static Sorcery Create(Player owner, TriggerManager triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(triggers);

        var card = new Sorcery(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);

        var storm = StormHelper.Build(card, owner);
        card.AddAbility(storm);
        triggers.RegisterTriggeredAbility(storm);

        return card;
    }

    /// <summary>
    /// Build the "target opponent loses 2 life and you gain 2 life"
    /// SpellDefinition. The chosen target token is resolved via
    /// <paramref name="targetResolver"/> (typically the agent's chosen
    /// <see cref="Player"/> passed through verbatim — same pattern as
    /// Brain Freeze / Grief).
    /// </summary>
    /// <param name="controller">The Tendrils caster — the player who
    /// gains 2 life on resolution (CR 119.3).</param>
    /// <param name="targetResolver">Resolves the raw target token chosen
    /// by the caster (expected to yield a <see cref="Player"/>). When the
    /// resolver returns anything that isn't a <see cref="Player"/> the
    /// life-loss half no-ops per CR 608.2b (illegal target at resolution);
    /// the controller's life-gain half still fires (no target — CR 119.3
    /// "do as much as possible").</param>
    public static SpellDefinition BuildDefinition(
        Player controller,
        Func<object, object> targetResolver)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(targetResolver);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: new[]
            {
                TargetRequest.For(TargetSpec.Player(), BotIntent.Burn),
            },
            EffectFactory: p =>
            {
                var raw = p.Targets[0][0];
                var resolved = targetResolver(raw);
                return new IEffect[]
                {
                    new Effect(
                        $"{CardName} — target player loses {LifeSwing} life and you gain {LifeSwing} life",
                        () =>
                        {
                            // CR 608.2b — illegal target: life-loss half
                            // does nothing. Controller's life-gain half
                            // is not target-gated and still fires.
                            if (resolved is Player target)
                            {
                                Fx.LoseLife(target, LifeSwing);
                            }
                            Fx.GainLife(controller, LifeSwing);
                        }),
                };
            });
    }
}
