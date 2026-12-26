using FluentAssertions;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "unit test of the helper the card inventories share")]
public sealed class ExceptionInventoryTests : IDisposable
{
    private readonly string _path = Path.GetTempFileName();

    public void Dispose() => File.Delete(_path);

    private void Check(string[] measured, bool update = false, int atLeast = 1) =>
        ExceptionInventory.ShouldList(_path, "# card\tverdict", "kept", measured, atLeast, update, "the file is current");

    [Fact]
    public void ACardWithTheUsualVerdict_NeedsNoLine()
    {
        File.WriteAllLines(_path, ["# card\tverdict", "B\tdiffers"]);
        Check(["A\tkept", "B\tdiffers", "C\tkept"]);
    }

    [Theory]
    [InlineData("A\tdiffers", "B\tdiffers")] // a card became unusual
    [InlineData("A\tkept", "B\tkept")] // a listed card became usual
    [InlineData("A\tkept", "B\tlost")] // a listed verdict changed
    public void AnUnusualVerdictTheFileDoesNotSay_Fails(string a, string b)
    {
        File.WriteAllLines(_path, ["# card\tverdict", "B\tdiffers"]);
        FluentActions.Invoking(() => Check([a, b])).Should().Throw<XunitException>();
    }

    [Fact]
    public void Updating_WritesTheExceptionsOnly()
    {
        Check(["A\tkept", "B\tdiffers"], update: true);
        File.ReadAllLines(_path).Should().Equal("# card\tverdict", "B\tdiffers");
    }

    [Fact]
    public void AGuardThatLostItsClass_Fails() =>
        FluentActions.Invoking(() => Check(["A\tkept"], atLeast: 2)).Should().Throw<XunitException>();

    private void CheckListed(string[] measured, params string[] listed) =>
        ExceptionInventory.ShouldList(_path, "# card\tverdict", "kept", measured, atLeast: 100, update: false,
            "the file is current", new CardFilter(listed));

    [Fact]
    public void Filtered_OnlyTheListedCardsRowsAreCompared_AndTheFloorIsNotApplied()
    {
        File.WriteAllLines(_path, ["# card\tverdict", "B\tdiffers", "Z\tlost"]);
        CheckListed(["A\tkept", "B\tdiffers"], "A", "B");
    }

    [Theory]
    [InlineData("A\tdiffers", "B\tdiffers")] // a listed card became unusual and has no row
    [InlineData("A\tkept", "B\tkept")] // a listed card with a row became usual
    public void Filtered_AListedCardsWrongRow_Fails(string a, string b)
    {
        File.WriteAllLines(_path, ["# card\tverdict", "B\tdiffers"]);
        FluentActions.Invoking(() => CheckListed([a, b], "A", "B")).Should().Throw<XunitException>();
    }

    [Fact]
    public void Filtered_ARowOfAListedCardThatIsNoLongerMeasured_Fails()
    {
        File.WriteAllLines(_path, ["# card\tverdict", "B\tdiffers"]);
        FluentActions.Invoking(() => CheckListed([], "B")).Should().Throw<XunitException>();
    }

    [Fact]
    public void CohortWriter_PreservesRowsOutsideTheSelection()
    {
        File.WriteAllLines(_path, ["# card\tverdict", "B\tdiffers", "Z\tlost"]);
        ExceptionInventory.ShouldList(_path, "# card\tverdict", "kept", ["A\tunmeasured", "B\tkept"],
            atLeast: 100, update: true, "the file is current", new CardFilter(["A", "B"]), preserveOtherCards: true);
        File.ReadAllLines(_path).Should().Equal("# card\tverdict", "A\tunmeasured", "Z\tlost");
    }

    [Fact]
    public void Filtered_AnUpdateIsRefused_AndTheFileIsNotWritten()
    {
        File.WriteAllLines(_path, ["# card\tverdict", "Z\tlost"]);
        FluentActions.Invoking(() => ExceptionInventory.ShouldList(_path, "# card\tverdict", "kept", ["A\tkept"],
                atLeast: 1, update: true, "the file is current", new CardFilter(["A"])))
            .Should().Throw<InvalidOperationException>();
        File.ReadAllLines(_path).Should().Equal("# card\tverdict", "Z\tlost");
    }
}
