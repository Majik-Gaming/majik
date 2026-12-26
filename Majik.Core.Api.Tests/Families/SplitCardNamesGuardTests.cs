using Majik.Core.CardData;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary><c>ObjectNames.DistinctCount</c> takes the objects with two names in any order (CR 201.2b). That is right only
/// while no name of a split card is on another card.</summary>
[Trait("Category", "Guard")]
public sealed class SplitCardNamesGuardTests
{
    [Fact]
    public void NoNameOfASplitCardIsOnAnotherCard()
    {
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        var split = pool.Where(card => card.Layout == "split").Select(card => card.Name).Distinct()
            .SelectMany(name => name.Split(" // ")).ToList();
        Assert.NotEmpty(split);
        Assert.Empty(split.GroupBy(name => name).Where(group => group.Count() > 1).Select(group => group.Key));
        Assert.Empty(split.Intersect(pool.Select(card => card.Name)));
    }
}
