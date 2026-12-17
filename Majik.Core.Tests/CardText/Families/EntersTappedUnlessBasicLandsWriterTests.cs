using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class EntersTappedUnlessBasicLandsWriterTests
{
    private static readonly EntersTappedUnlessBasicLandsFamily Family = new();

    private static readonly ObjectFilter Basic = ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic);

    private static PermanentsControlled AtLeast(int number) => new(CountedControl.You, number, Basic);

    [Theory]
    [InlineData(2, "two")]
    [InlineData(3, "three")]
    [InlineData(5, "five")]
    public void TheNumberIsWritten(int number, string word)
    {
        var card = Written(Row("Zz Fixture Land", "Land", $"This land enters tapped unless you control {word} or more basic lands.",
            cost: null, power: null, toughness: null));

        card.Definition.Faces[0].Abilities.Should().ContainSingle()
            .Which.Should().Be(new EntersTappedUnlessDef(AtLeast(number)));
        DefinitionSource.Write(card).Should().Contain("WithAbility(new EntersTappedUnlessDef(new Effects.PermanentsControlled("
            + $"Effects.CountedControl.You, {number}, (ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic)))))");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public void ANumberNoLineSpells_IsNotWritten(int number) =>
        ((IAbilitySourceWriter)Family).TryWriteAbility(
            new EntersTappedUnlessDef(AtLeast(number)), "Zz Fixture Land").Should().BeNull();

    /// <summary>"or fewer", and any land where the line asks for basic ones.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AnotherCount_IsNotWritten(bool atMost, bool anyLand) =>
        ((IAbilitySourceWriter)Family).TryWriteAbility(
            new EntersTappedUnlessDef(new PermanentsControlled(CountedControl.You, 2,
                anyLand ? ObjectFilter.Is(CardType.Land) : Basic, atMost)), "Zz Fixture Land").Should().BeNull();

    [Fact]
    public void AnotherCondition_IsNotWritten() =>
        ((IAbilitySourceWriter)Family).TryWriteAbility(
            new EntersTappedUnlessDef(new APlayerHasLifeAtMost(13)), "Zz Fixture Land").Should().BeNull();

    /// <summary>"other lands" counts any land (CR 305), not basic lands, and "a basic land" is another wording: this
    /// family reads and defines neither.</summary>
    [Theory]
    [InlineData("This land enters tapped unless you control two or more other lands.")]
    [InlineData("This land enters tapped unless you control two or fewer other lands.")]
    [InlineData("This land enters tapped unless you control a basic land.")]
    [InlineData("This land enters tapped unless you control two or more basic lands. You gain 1 life.")]
    public void ANearMiss_IsNotRead(string text) => Family.Read(null, text).Should().BeNull();
}
