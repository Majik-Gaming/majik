using Majik.Core.CardData.Definitions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Triskelion (Antiquities, {6}).
///
/// Triskelion is an Artifact Creature — Construct 1/1.
/// Oracle text:
///   "This creature enters with three +1/+1 counters on it.
///    Remove a +1/+1 counter from this creature: It deals 1 damage to any target."
///
/// Thin wrapper that loads
/// <c>Majik.Core/CardData/Cards/triskelion.json</c> and lets
/// <see cref="CardDefinitionFactory"/> build the runtime card.
/// <list type="bullet">
///   <item><b>Enters with three +1/+1 counters</b> — not in the JSON:
///     <see cref="EntersWithCountersBinder"/> registers the replacement from
///     the oracle text (CR 122.6, 614.1c).</item>
///   <item><b>Ping</b> — "Remove a +1/+1 counter from this creature: It deals
///     1 damage to any target." A remove-+1/+1-counter activated ability whose
///     <c>deal_damage</c> effect declares a 1..1 "any target"
///     <see cref="Majik.Core.Players.Agents.TargetRequest"/>; the shared
///     <see cref="Majik.Core.Targeting.TargetCollection"/> pipeline collects
///     the pick and 1 damage is routed via
///     <see cref="Majik.Core.Primitives.Fx.DealDamageAny"/> at resolution
///     (CR 115.3 / 306.7 / 608.2b). Identical in shape to Walking Ballista's
///     ping.</item>
/// </list>
/// </summary>
[CardName("Triskelion")]
public static class TriskelionFactory
{
    /// <summary>Canonical printed name.</summary>
    public const string CardName = "Triskelion";

    private static readonly CardDefinition Definition =
        CardDefinitionLoader.FromEmbeddedResource("triskelion");

    /// <summary>
    /// Construct a Triskelion for the given owner. The returned
    /// <see cref="Creature"/> also carries
    /// <see cref="Cards.Types.CardType.Artifact"/> (multi-type — CR 301.1 /
    /// 302.1) and the ping ability described in the class xmldoc.
    /// </summary>
    public static Creature Create(Player owner) =>
        Create(owner, replacements: null);

    /// <summary>Construct Triskelion with optional replacement-bus wiring.</summary>
    public static Creature Create(Player owner, ReplacementBus? replacements) =>
        (Creature)CardDefinitionFactory.Build(Definition, owner, replacements);
}
