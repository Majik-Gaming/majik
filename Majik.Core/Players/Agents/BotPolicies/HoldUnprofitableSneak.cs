using Majik.Core.Cards;
using Majik.Core.Costs;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 702.190. Keep the attacker when the returning cost outweighs the spell.</summary>
internal sealed class HoldUnprofitableSneak() : CastHold(98, 98)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Alternative is PrintedAlternativeCost { Spec.Keyword: AlternativePriceKeyword.Sneak } price
        && !SneakReturnPolicy.Improves(cast.Card, cast.Definition, price, cast.Game);
}
