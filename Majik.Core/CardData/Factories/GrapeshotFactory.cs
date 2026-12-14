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
/// Named-card factory for Grapeshot (Time Spiral / many reprints, {1}{R}).
///
/// Sorcery. Oracle text:
///   "Grapeshot deals 1 damage to any target.
///    Storm (When you cast this spell, copy it for each spell cast before
///    it this turn. You may choose new targets for the copies.)"
///
/// ## Implemented (v1)
/// - Sorcery {1}{R} (Red) card shape with owner / controller wired.
/// - <b>1 damage to any target</b> — <see cref="BuildSpellDefinition"/>
///   declares a single "any target" <see cref="TargetRequest"/> and on
///   resolve deals 1 damage through <see cref="Fx.DealDamageAny"/>, which
///   routes creature / player / planeswalker / battle targets correctly
///   (CR 115.3). Same shape as <see cref="LightningStrikeFactory"/> / <see cref="ShockFactory"/>.
/// - <b>Storm (CR 702.40a)</b> — <see cref="StormHelper.Build"/>: one copy for
///   each other spell cast before it this turn, by any player; the copies'
///   controller may choose new targets for them (CR 707.10c).
/// </summary>
[CardName("Grapeshot")]
public static class GrapeshotFactory
{
    public const string CardName = "Grapeshot";
    public const string PrintedManaCost = "{1}{R}";
    public const int Damage = 1;

    /// <summary>
    /// Grapeshot as a Sorcery card with its storm trigger.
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
    /// Build the "Grapeshot deals 1 damage to any target" SpellDefinition.
    /// The chosen target token is resolved via <paramref name="resolver"/>
    /// and routed through <see cref="Fx.DealDamageAny"/> so creature /
    /// player / planeswalker / battle targets all resolve correctly
    /// (CR 115.3). When the resolver returns an illegal target the effect
    /// no-ops per CR 608.2b.
    /// </summary>
    /// <param name="resolver">Resolves the raw target token chosen by the
    /// caster (same pattern as <see cref="LightningStrikeFactory"/>).</param>
    public static SpellDefinition BuildSpellDefinition(Func<object, object> resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: new[]
            {
                TargetRequest.For(TargetSpec.AnyTarget()),
            },
            EffectFactory: chosen =>
            {
                var target = resolver(chosen.Targets[0][0]);
                return new IEffect[]
                {
                    Fx.Inline($"Grapeshot: {Damage} damage to any target", () =>
                        Fx.DealDamageAny(target, Damage)),
                };
            });
    }
}
