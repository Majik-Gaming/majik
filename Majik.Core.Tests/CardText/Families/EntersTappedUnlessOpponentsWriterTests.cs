using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of two families' writers")]
public sealed class EntersTappedUnlessOpponentsWriterTests
{
    private static readonly IAbilitySourceWriter Players = new EntersTappedUnlessOpponentCountFamily();
    private static readonly IAbilitySourceWriter TheirLands = new EntersTappedUnlessOpponentsLandsFamily();
    private static readonly ObjectFilter Lands = ObjectFilter.Is(CardType.Land);

    [Theory]
    [InlineData("two", 2)]
    [InlineData("seven", 7)]
    public void TheNumberOfOpponentsIsWritten(string word, int number)
    {
        var card = Written(Row("Zz Fixture Land", "Land", $"This land enters tapped unless you have {word} or more opponents.",
            cost: null, power: null, toughness: null));

        card.Definition.Faces[0].Abilities.Should().ContainSingle()
            .Which.Should().Be(new EntersTappedUnlessDef(new OpponentsAtLeast(number)));
        DefinitionSource.Write(card).Should().Contain($"WithAbility(new EntersTappedUnlessDef(new Effects.OpponentsAtLeast({number})))");
    }

    [Theory]
    [InlineData("eight", 8)]
    [InlineData("twelve", 12)]
    public void TheNumberOfTheirLandsIsWritten(string word, int number)
    {
        var card = Written(Row("Zz Fixture Land", "Land", $"This land enters tapped unless your opponents control {word} or more lands.",
            cost: null, power: null, toughness: null));

        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should()
            .Be(new EntersTappedUnlessDef(new PermanentsControlled(CountedControl.YourOpponents, number, Lands)));
        DefinitionSource.Write(card).Should().Contain(
            $"WithAbility(new EntersTappedUnlessDef(new Effects.PermanentsControlled(Effects.CountedControl.YourOpponents, {number}, ");
    }

    public static TheoryData<EntersUntappedCondition> OtherConditions() => new()
    {
        new OpponentsAtLeast(1),
        new OpponentsAtLeast(21),
        new APlayerHasLifeAtMost(13),
        new PermanentsControlled(CountedControl.You, 8, Lands),
        new PermanentsControlled(CountedControl.YourOpponents, 8, Lands, AtMost: true),
        new PermanentsControlled(CountedControl.YourOpponents, 1, Lands),
        new PermanentsControlled(CountedControl.YourOpponents, 8, ObjectFilter.Is(CardType.Creature)),
    };

    /// <summary>A side, a number, a filter or an "or fewer" no line of these families prints is not written.</summary>
    [Theory]
    [MemberData(nameof(OtherConditions))]
    public void AConditionNoLineSays_IsNotWritten(EntersUntappedCondition condition)
    {
        Players.TryWriteAbility(new EntersTappedUnlessDef(condition), "Zz Fixture Land").Should().BeNull();
        TheirLands.TryWriteAbility(new EntersTappedUnlessDef(condition), "Zz Fixture Land").Should().BeNull();
    }

    [Fact]
    public void AnotherFrame_IsNotWritten()
    {
        Players.TryWriteAbility(new EntersTappedDef(), "Zz Fixture Land").Should().BeNull();
        TheirLands.TryWriteAbility(new EntersTappedDef(), "Zz Fixture Land").Should().BeNull();
    }
}
