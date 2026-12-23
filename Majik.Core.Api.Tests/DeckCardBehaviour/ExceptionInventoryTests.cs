using FluentAssertions;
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
}
