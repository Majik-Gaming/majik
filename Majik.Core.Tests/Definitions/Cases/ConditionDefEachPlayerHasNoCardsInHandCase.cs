using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="ConditionDef.EachPlayerHasNoCardsInHand"/> (#5662).</summary>
internal sealed class ConditionDefEachPlayerHasNoCardsInHandCase : RecordCase<ConditionDef.EachPlayerHasNoCardsInHand>
{
    protected override ConditionDef.EachPlayerHasNoCardsInHand Make() => new ConditionDef.EachPlayerHasNoCardsInHand();
}
