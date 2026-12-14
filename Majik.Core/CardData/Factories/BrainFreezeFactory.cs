using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Brain Freeze (Scourge, {U}{U}).
///
/// Instant. Oracle text:
///   "Target player mills three cards.
///    Storm (When you cast this spell, copy it for each spell cast before
///    it this turn. You may choose new targets for the copies.)"
///
/// ## Implemented (v1)
/// - Instant {1}{U} (Blue) card shape with owner / controller wired.
/// - <b>Mill 3 target player</b> — <see cref="BuildDefinition"/> declares
///   a single "target player" <see cref="TargetRequest"/> and on resolve
///   mills 3 cards from the chosen player via
///   <see cref="MillAction.Apply"/>. Matches the
///   <see cref="Majik.Core.CardData.SpellTemplates.Templates.Library.LibrarySpellFactory"/>
///   <c>MillTargetSpell</c> shape used by template-bound mill spells.
/// - <b>Storm (CR 702.40a)</b> — <see cref="StormHelper.Build"/>: one copy for
///   each other spell cast before it this turn, by any player; the copies'
///   controller may choose new targets for them (CR 707.10c).
/// </summary>
[CardName("Brain Freeze")]
public static class BrainFreezeFactory
{
    public const string CardName = "Brain Freeze";
    public const string PrintedManaCost = "{1}{U}";
    public const int MillCount = 3;

    /// <summary>
    /// Brain Freeze as an Instant card with its storm trigger.
    /// </summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Instant(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(StormHelper.Build(card, owner));

        return card;
    }

    /// <summary>
    /// <see cref="Create(Player)"/> with the storm trigger registered on
    /// <paramref name="triggers"/>.
    /// </summary>
    public static Instant Create(Player owner, TriggerManager triggers)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ArgumentNullException.ThrowIfNull(triggers);

        var card = new Instant(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);

        var storm = StormHelper.Build(card, owner);
        card.AddAbility(storm);
        triggers.RegisterTriggeredAbility(storm);

        return card;
    }

    /// <summary>
    /// Build the "target player mills three cards" SpellDefinition. The
    /// chosen target token is resolved via <paramref name="targetResolver"/>
    /// (typically the agent's chosen <see cref="Player"/> passed through
    /// verbatim — same pattern as Aether Gust / Force of Negation).
    /// </summary>
    /// <param name="targetResolver">Resolves the raw target token chosen
    /// by the caster (expected to yield a <see cref="Player"/>). When the
    /// resolver returns anything that isn't a <see cref="Player"/> the
    /// effect no-ops per CR 608.2b (illegal target at resolution).</param>
    public static SpellDefinition BuildDefinition(
        Func<object, object> targetResolver)
    {
        ArgumentNullException.ThrowIfNull(targetResolver);

        return new SpellDefinition(
            Modes: Array.Empty<string>(),
            HasVariableX: false,
            TargetRequests: new[]
            {
                TargetRequest.For(TargetSpec.Player(), BotIntent.Mill),
            },
            EffectFactory: p =>
            {
                var raw = p.Targets[0][0];
                var resolved = targetResolver(raw);
                return new IEffect[]
                {
                    new Effect(
                        $"Brain Freeze — target player mills {MillCount} cards",
                        () =>
                        {
                            if (resolved is not Player target) return;
                            MillAction.Apply(target, MillCount);
                        }),
                };
            });
    }
}
