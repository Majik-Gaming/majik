using FluentAssertions;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class RevealOrEntersTappedWriterTests
{
    private static readonly RevealOrEntersTappedFamily Family = new();

    private static string Line(string types) =>
        $"As this land enters, you may reveal {types} card from your hand. If you don't, this land enters tapped.";

    [Theory]
    [InlineData("a Mountain or Forest", CardSubtype.Mountain, CardSubtype.Forest)]
    [InlineData("an Island or Swamp", CardSubtype.Island, CardSubtype.Swamp)]
    [InlineData("a Plains or Island", CardSubtype.Plains, CardSubtype.Island)]
    public void TheTwoTypesAreWritten(string printed, CardSubtype first, CardSubtype second)
    {
        var card = Written(Row("Zz Fixture Land", "Land", Line(printed), cost: null, power: null, toughness: null));

        card.Definition.Faces[0].Abilities.Should().ContainSingle()
            .Which.Should().Be(new RevealOrEntersTappedDef(Seq.Of(first, second)));
        DefinitionSource.Write(card).Should().Contain(
            $"WithAbility(new RevealOrEntersTappedDef(Seq.Of(CardSubtype.{first}, CardSubtype.{second})))");
    }

    [Theory]
    [InlineData("As this land enters, you may reveal a Floop card from your hand. If you don't, this land enters tapped.")]
    [InlineData("As this land enters, you may reveal a Mountain card from your hand. If you don't, this land enters tapped.")]
    [InlineData("As this land enters, you may reveal a Forest or Forest card from your hand. If you don't, this land enters tapped.")]
    [InlineData("As this land enters, you may reveal a Island or Swamp card from your hand. If you don't, this land enters tapped.")]
    [InlineData("As this land enters, you may reveal a Mountain or Forest card from your hand. If you don't, it enters tapped.")]
    [InlineData("As this land enters, you may reveal a Mountain or Forest card from your hand. If you don't, this land enters tapped unless you control a Mountain.")]
    [InlineData("As this land enters, you may reveal a Mountain or Forest card from your hand.")]
    public void ANearMiss_IsNotRead(string text) =>
        Family.Read(Row("Zz Fixture Land", "Land", text, cost: null, power: null, toughness: null), text).Should().BeNull();

    [Fact]
    public void OneCreatureTypeIsReadAndWritten()
    {
        var text = Line("an Elf");
        var card = Written(Row("Zz Fixture Land", "Land", text, cost: null, power: null, toughness: null));
        card.Definition.Faces[0].Abilities.Should().ContainSingle()
            .Which.Should().Be(new RevealOrEntersTappedDef(Seq.Of(CardSubtype.Elf)));
        DefinitionSource.Write(card).Should().Contain(
            "WithAbility(new RevealOrEntersTappedDef(Seq.Of(CardSubtype.Elf)))");
    }

    [Fact]
    public void TheLineOnACardThatIsNoLand_IsNotRead() =>
        Family.Read(Row("Zz Fixture Relic", "Artifact", Line("a Mountain or Forest"), cost: "{1}", power: null, toughness: null),
            Line("a Mountain or Forest")).Should().BeNull();

    [Fact]
    public void AnExceptionOrAnotherShape_IsNotWritten()
    {
        var writer = (IAbilitySourceWriter)Family;
        var types = Seq.Of(CardSubtype.Mountain, CardSubtype.Forest);

        writer.TryWriteAbility(new RevealOrEntersTappedDef(types, new APlayerHasLifeAtMost(13)), "Zz Fixture Land").Should().BeNull();
        writer.TryWriteAbility(new RevealOrEntersTappedDef(Seq.Of(CardSubtype.Mountain)), "Zz Fixture Land").Should().BeNull();
        writer.TryWriteAbility(new RevealOrEntersTappedDef(Seq.Of(CardSubtype.Mountain, CardSubtype.Elf)), "Zz Fixture Land").Should().BeNull();
        writer.TryWriteAbility(new EntersTappedDef(), "Zz Fixture Land").Should().BeNull();
    }
}
