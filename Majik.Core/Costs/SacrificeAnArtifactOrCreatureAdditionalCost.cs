using Majik.Core.Targeting;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// "As an additional cost to cast this spell, sacrifice an artifact or
/// creature." — Deadly Dispute (Commander Legends: Battle for Baldur's Gate
/// / reprints, {1}{B}). Disjunctive additional cost (CR 601.2f) where the
/// caster picks ONE permanent — an artifact OR a creature they control — to
/// sacrifice at announcement time.
///
/// ## v1 picker policy
/// </summary>
public sealed class SacrificeAnArtifactOrCreatureAdditionalCost : SacrificeOneAdditionalCost
{
    public SacrificeAnArtifactOrCreatureAdditionalCost(IEventBus? eventBus = null)
        : base(ObjectFilter.Is(CardType.Artifact) | ObjectFilter.Is(CardType.Creature)) { }

    public Permanent? Sacrificed => SacrificedPermanent;

    public override string Description => "sacrifice an artifact or creature";

}
