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
        One(Either(CardSubtype.Mountain, CardSubtype.Mountain)),
        One(Either(CardSubtype.Mountain, CardSubtype.Gate)),
        One(ObjectFilter.Is(CardSubtype.Mountain)),
        new APlayerHasLifeAtMost(13),
    };

    [Theory]
    [MemberData(nameof(NotACheckLand))]
    public void AnotherCondition_IsNotWritten(EntersUntappedCondition condition) =>
        ((IAbilitySourceWriter)Family).TryWriteAbility(new EntersTappedUnlessDef(condition), "Zz Fixture Land").Should().BeNull();
}
