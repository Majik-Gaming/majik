using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class EntersTappedUnlessPlayerLifeWriterTests
{
    private static readonly EntersTappedUnlessPlayerLifeFamily Family = new();

    [Theory]
    [InlineData(13)]
    [InlineData(12)]
    [InlineData(2)]
    public void TheNumberIsWritten(int number)
    {
        var card = Written(Row("Zz Fixture Land", "Land", $"This land enters tapped unless a player has {number} or less life.",
            cost: null, power: null, toughness: null));

        card.Definition.Faces[0].Abilities.Should().ContainSingle()
            .Which.Should().Be(new EntersTappedUnlessDef(new APlayerHasLifeAtMost(number)));
        DefinitionSource.Write(card).Should().Contain($"WithAbility(new EntersTappedUnlessDef(new Effects.APlayerHasLifeAtMost({number})))");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void ANumberNoCardPrints_IsNotWritten(int number) =>
        ((IAbilitySourceWriter)Family).TryWriteAbility(new EntersTappedUnlessDef(new APlayerHasLifeAtMost(number)), "Zz Fixture Land")
            .Should().BeNull();

    [Fact]
    public void AnotherFrame_IsNotWritten() =>
        ((IAbilitySourceWriter)Family).TryWriteAbility(new EntersTappedDef(), "Zz Fixture Land").Should().BeNull();
}
