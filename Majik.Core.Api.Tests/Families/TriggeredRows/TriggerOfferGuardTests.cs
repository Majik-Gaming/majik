using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class TriggerOfferGuardTests
{
    [Fact]
    public void EveryOfferHasADistinctValue()
    {
        var duplicates = Enum.GetNames<TriggerOffer>()
            .GroupBy(Enum.Parse<TriggerOffer>)
            .Where(names => names.Count() > 1)
            .Select(names => string.Join(", ", names))
            .ToArray();

        Assert.True(duplicates.Length == 0,
            $"Assign distinct values in TriggerProduct.cs to these TriggerOffer members: {string.Join("; ", duplicates)}.");
    }
}
