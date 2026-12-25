using Majik.Core.Costs;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>"Discard a card": discard cards from your hand (CR 701.9). A filter
    /// ("a creature card") is the object filter of the cards that may be discarded.</summary>
    public sealed record Discard : CostDef
    {
        public Discard(int count, ObjectFilter? filter = null, ObjectCostGroup? group = null)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(count, group?.Range is null ? 1 : 0);
            Count = count;
            Filter = filter;
            Group = group;
        }

        public int Count { get; }

        public ObjectFilter? Filter { get; }

        public ObjectCostGroup? Group { get; }

        internal override int PointsGivenUp(Cards.Permanent source) => Players.Agents.CreatureSacrificeActivationPolicy.PointsPerCard * Count;

        // A card for a life is a bad trade until the life matters.
        internal override bool BotKeeps(Players.Agents.BotCostQuestion question) => question.Effect is EffectDef.GainLife
            && question.Self.LifeTotal > Players.Agents.CreatureSacrificeActivationPolicy.LifeFloor;

        internal override ICost Bind(CostContext context) =>
            Filter is null && Group is null
                ? Count == 1 ? new DiscardACardCost() : new DiscardCardsCost(Count)
                : new DiscardFilteredCost(Filter ?? ObjectFilter.Any, Count, source: context.Card, group: Group);

        internal override IAdditionalCost AsAdditionalCost() =>
            this is { Count: 1, Filter: null, Group: null } ? new DiscardACardAdditionalCost() : base.AsAdditionalCost();
    }
}
