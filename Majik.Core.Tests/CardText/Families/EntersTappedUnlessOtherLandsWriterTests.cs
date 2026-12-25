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
public sealed class EntersTappedUnlessOtherLandsWriterTests
{
    private static readonly ObjectFilter Lands = ObjectFilter.Is(CardType.Land);

    private static PermanentsControlled Other(int count, bool atMost, ObjectFilter? filter = null,
        CountedControl whose = CountedControl.You) => new(whose, count, filter ?? Lands, atMost);

    [Theory]
    [InlineData("two or more", 2, false)]
    [InlineData("two or fewer", 2, true)]
    [InlineData("three or more", 3, false)]
    [InlineData("four or fewer", 4, true)]
    public void TheThresholdAndItsSideAreWritten(string words, int count, bool atMost)
    {
        var card = Written(Row("Zz Fixture Land", "Land", $"This land enters tapped unless you control {words} other lands.",
            cost: null, power: null, toughness: null));

        card.Definition.Faces[0].Abilities.Should().ContainSingle()
            .Which.Should().Be(new EntersTappedUnlessDef(Other(count, atMost)));
        DefinitionSource.Write(card).Should().Contain("WithAbility(new EntersTappedUnlessDef(new Effects.PermanentsControlled("
            + $"Effects.CountedControl.You, {count}, ObjectFilter.Is(CardType.Land){(atMost ? ", AtMost: true" : "")})))");
    }

    public static TheoryData<EntersUntappedCondition> NotAnOtherLandsCount() => new()
    {
        Other(1, atMost: false),
        Other(6, atMost: true),
        Other(2, atMost: false, whose: CountedControl.YourOpponents),
        Other(2, atMost: true, whose: CountedControl.YourOpponents),
        Other(2, atMost: true, ObjectFilter.Is(CardType.Creature)),
        new APlayerHasLifeAtMost(13),
    };

    [Theory]
    [MemberData(nameof(NotAnOtherLandsCount))]
    public void AnotherCondition_IsNotWritten(EntersUntappedCondition condition)
    {
        foreach (var family in new IAbilitySourceWriter[]
                 { new EntersTappedUnlessMoreOtherLandsFamily(), new EntersTappedUnlessFewerOtherLandsFamily() })
            family.TryWriteAbility(new EntersTappedUnlessDef(condition), "Zz Fixture Land").Should().BeNull();
    }
}
