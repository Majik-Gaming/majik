using Majik.Core.Costs;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>"Exile this artifact" (CR 118.3, 602.2b, 406.1): the source itself leaves as the cost is paid, so it is
    /// gone even if the ability is countered. <paramref name="PrintedReference"/> is what the line calls the source
    /// (CR 201.5).</summary>
    public sealed record ExileSelf(string PrintedReference) : CostDef
    {
        /// <summary>"Exile this artifact", named so a generated definition holds no rules text.</summary>
        internal static ExileSelf ThisArtifact { get; } = new("this artifact");

        internal static ExileSelf FromGraveyard { get; } = new("this card") { FromYourGraveyard = true };

        public bool FromYourGraveyard { get; init; }

        internal override int PointsGivenUp(Cards.Permanent source) => Players.Agents.SacrificeTradePolicy.GiveUpValue(source);

        internal override ICost Bind(CostContext context) => FromYourGraveyard
            ? new ExileSelfFromGraveyardCost(context.Card) : new ExileSelfCost(context.Permanent);
    }
}
