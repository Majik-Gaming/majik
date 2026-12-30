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
public sealed class EntersTappedUnlessYouControlWriterTests
{
    private static readonly EntersTappedUnlessYouControlFamily Family = new();

    private static ObjectFilter Either(CardSubtype first, CardSubtype second) =>
        ObjectFilter.Is(first) | ObjectFilter.Is(second);

    private static PermanentsControlled One(ObjectFilter filter, int count = 1, bool atMost = false,
        CountedControl whose = CountedControl.You) => new(whose, count, filter, atMost);

    [Theory]
    [InlineData("a Mountain or a Plains", CardSubtype.Mountain, CardSubtype.Plains)]
    [InlineData("an Island or a Swamp", CardSubtype.Island, CardSubtype.Swamp)]
    public void TheTwoTypesAreWritten_InThePrintedOrder(string words, CardSubtype first, CardSubtype second)
    {
        var card = Written(Row("Zz Fixture Land", "Land", $"This land enters tapped unless you control {words}.",
            cost: null, power: null, toughness: null));

        card.Definition.Faces[0].Abilities.Should().ContainSingle()
            .Which.Should().Be(new EntersTappedUnlessDef(One(Either(first, second))));
        DefinitionSource.Write(card).Should().Contain("WithAbility(new EntersTappedUnlessDef(new Effects.PermanentsControlled("
            + $"Effects.CountedControl.You, 1, (ObjectFilter.Is(CardSubtype.{first}) | ObjectFilter.Is(CardSubtype.{second})))))");
    }

    public static TheoryData<EntersUntappedCondition> NotACheckLand() => new()
    {
        One(Either(CardSubtype.Mountain, CardSubtype.Plains), count: 2),
        One(Either(CardSubtype.Mountain, CardSubtype.Plains), atMost: true),
        One(Either(CardSubtype.Mountain, CardSubtype.Plains), whose: CountedControl.YourOpponents),
        One(ObjectFilter.Is(CardType.Land), count: 2),
        One(ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic), count: 2),
        new APlayerHasLifeAtMost(13),
    };

    [Theory]
    [MemberData(nameof(NotACheckLand))]
    public void AnotherCondition_IsNotWritten(EntersUntappedCondition condition) =>
        ((IAbilitySourceWriter)Family).TryWriteAbility(new EntersTappedUnlessDef(condition), "Zz Fixture Land").Should().BeNull();

    [Theory]
    [InlineData("a Mountain", 1)]
    [InlineData("a Swamp", 1)]
    [InlineData("a basic land", 1)]
    [InlineData("a legendary creature", 1)]
    [InlineData("a Mount or Vehicle", 1)]
    [InlineData("an Equipment", 1)]
    [InlineData("a planeswalker", 1)]
    [InlineData("three or more other Forests", 3)]
    [InlineData("three or more other Plains", 3)]
    public void ANounAfterYouControl_IsReadAndPrintsBack(string words, int count)
    {
        var card = Written(Row("Zz Fixture Land", "Land", $"This land enters tapped unless you control {words}.",
            cost: null, power: null, toughness: null));

        var condition = card.Definition.Faces[0].Abilities.Should().ContainSingle()
            .Which.Should().BeOfType<EntersTappedUnlessDef>().Which.Condition
            .Should().BeOfType<PermanentsControlled>().Subject;
        (condition.Whose, condition.Count, condition.AtMost).Should().Be((CountedControl.You, count, false));
        DefinitionSource.Write(card).Should().Contain("new EntersTappedUnlessDef(new Effects.PermanentsControlled(");
    }

    [Theory]
    [InlineData("a Forest or a Forest")]
    [InlineData("three or more Forests")]
    [InlineData("one or more other Forests")]
    [InlineData("another Forest")]
    [InlineData("no Forests")]
    [InlineData("three or more other Forest")]
    [InlineData("three or more other Plainss")]
    [InlineData("an Forest")]
    public void ANearWording_IsNotReadByThisFamily(string words) =>
        Family.Read(null, $"This land enters tapped unless you control {words}.").Should().BeNull();

    // The land counts of the fast, slow and battle lands are their own families' (CR 614.1c).
    [Theory]
    [InlineData("two or more other lands")]
    [InlineData("two or fewer other lands")]
    [InlineData("two or more basic lands")]
    public void ALandCount_StaysTheLandCountFamilys(string words) =>
        Family.Read(null, $"This land enters tapped unless you control {words}.").Should().BeNull();
}
