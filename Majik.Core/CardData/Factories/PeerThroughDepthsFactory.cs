using Majik.Core.Abilities;
using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

using Majik.Core.Game;
using Majik.Core.CardData.SpellTemplates;
namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Peer Through Depths (Champions of Kamigawa, {1}{U}).
///
/// Instant — Arcane. Oracle text (verified against Scryfall 2026-06-01):
///   "Look at the top five cards of your library. You may reveal an instant
///    or sorcery card from among them and put it into your hand. Put the rest
///    on the bottom of your library in any order."
///
/// The whole card is one call of <see cref="RevealAndChoose.LookRevealAndTakeAsync"/>.
/// </summary>
[CardName("Peer Through Depths")]
public static class PeerThroughDepthsFactory
{
    public const string CardName = "Peer Through Depths";
    public const string PrintedManaCost = "{1}{U}";

    /// <summary>JSON slug for the embedded base-shape definition.</summary>
    public const string Slug = "peer-through-depths";

    /// <summary>CR 701.20 — "Look at the top five cards of your library."</summary>
    public const int LookCount = 5;

    /// <summary>
    /// Result of the resolve. <see cref="Peeked"/> is every card looked at (top
    /// of library first), <see cref="Eligible"/> is the subset filtered to
    /// Instant or Sorcery, and <see cref="Picked"/> is the card the controller
    /// chose to reveal and put into hand — or <c>null</c> when the "may" was
    /// declined or no eligible card existed. After resolution the picked card
    /// (if any) is in the Hand zone and every other peeked card is at the bottom
    /// of the Library.
    /// </summary>
    public sealed record Result(
        IReadOnlyList<ICard> Peeked,
        IReadOnlyList<ICard> Eligible,
        ICard? Picked);

    /// <summary>
    /// Materialise the Instant card shape (name / Instant / Arcane / {1}{U})
    /// from the embedded JSON definition. Resolve behaviour is supplied on
    /// demand via <see cref="BuildResolveEffect"/>, mirroring
    /// <see cref="DigThroughTimeFactory"/> / <see cref="EchoingTruthFactory"/>.
    /// </summary>
    public static Instant Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var definition = CardDefinitionLoader.FromEmbeddedResource(Slug);
        var built = CardDefinitionFactory.Build(definition, owner);
        if (built is not Instant card)
        {
            throw new InvalidOperationException(
                $"Expected '{CardName}' to materialise as an Instant but got "
                + $"'{built.GetType().Name}'.");
        }

        return card;
    }

    /// <summary>
    /// Build Peer Through Depths's resolve effect — "look at top 5, you may
    /// reveal an instant or sorcery to hand, rest on bottom".
    /// </summary>
    /// <param name="caster">The spell's controller (CR 608.2 — resolves under
    /// its controller).</param>
    /// <param name="choosePick">Override for the eligible-card selector.
    /// Receives the instant/sorcery cards in the peeked five; returns the card
    /// to put into hand, or <c>null</c> to decline the "may" (CR 603.6c). When
    /// <c>null</c> the effect consults the resolution-time
    /// <see cref="IPlayerAgent"/> (or <see cref="AgentRegistry"/>); with no
    /// agent the deterministic fallback (first eligible card) applies.</param>
    /// <param name="onResolved">Optional callback invoked after the effect
    /// resolves with the full <see cref="Result"/>; lets tests observe the
    /// zone moves without re-querying every zone.</param>

    public static SpellDefinition Definition(SpellBindContext ctx) => new(
        Modes: Array.Empty<string>(), HasVariableX: false, TargetRequests: Array.Empty<TargetRequest>(),
        EffectFactory: _ => BuildResolveEffect(ctx.Caster));

    /// <summary>CR 401.4, 608.2d, 701.20a: may reveal an instant or sorcery card into hand; the rest on the bottom in any order.</summary>
    public static IReadOnlyList<IEffect> BuildResolveEffect(Player caster)
    {
        ArgumentNullException.ThrowIfNull(caster);
        return
        [
            new Effect("Peer Through Depths", async ctx => await RevealAndChoose.LookRevealAndTakeAsync(ctx, ctx.YouOf(caster), 5,
                static c => CurrentTypes.HasType(c, CardType.Instant) || CurrentTypes.HasType(c, CardType.Sorcery), "instant or sorcery card", "Peer Through Depths", max: 1, anyOrder: true).ConfigureAwait(false)),
        ];
    }
}
