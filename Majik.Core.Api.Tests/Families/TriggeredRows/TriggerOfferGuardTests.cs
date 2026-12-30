using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class TriggerOfferGuardTests
{
    // An amount is the shared slot and one bit for its meaning. A second member with that bit, alone or in an amount, would
    // be offered with the first even though their values differ.
    [Fact]
    public void EveryOfferHasADistinctValue()
    {
        var shared = Enum.GetNames<TriggerOffer>()
            .Where(name => name is not (nameof(TriggerOffer.None) or nameof(TriggerOffer.Amount)))
            .GroupBy(name => (long)(Enum.Parse<TriggerOffer>(name) & ~TriggerOffer.Amount))
            .Where(names => names.Count() > 1 || !long.IsPow2(names.Key))
            .Select(names => string.Join(", ", names))
            .ToArray();

        Assert.True(shared.Length == 0,
            $"Give each of these TriggerOffer members one unused bit in TriggerProduct.cs: {string.Join("; ", shared)}.");
    }
}
