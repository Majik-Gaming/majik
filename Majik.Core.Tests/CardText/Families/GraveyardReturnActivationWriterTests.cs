using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the whole-line reader and writer")]
public sealed class GraveyardReturnActivationWriterTests
{
    private const string Line = "{2}, {T}, Sacrifice this land: Return target Dragon creature card or Ugin planeswalker card from your graveyard to your hand.";
    private static readonly GraveyardReturnActivationFamily Family = new();

    [Theory]
    [InlineData("2", "Dragon", CardSubtype.Dragon)]
    [InlineData("4", "Goblin", CardSubtype.Goblin)]
    public void WritesTheCostsAndBothAlternativesWithOneOwnerScope(string price, string word, CardSubtype creature)
    {
        var text = Line.Replace("{2}", "{" + price + "}", StringComparison.Ordinal).Replace("Dragon", word, StringComparison.Ordinal);
        var row = Land(text);
        var reading = Family.Read(row, text)!;
        Family.TryRender(reading).Should().Be(text);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        var card = Written(row);
        var frame = card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().BeOfType<ActivatedAbilityDef>().Subject;
        frame.Costs.Should().Equal(new CostDef.Mana("{" + price + "}"), new CostDef.TapSelf(), CostDef.SacrificeSelf.ThisLand);
        frame.Targets.Should().ContainSingle().Which.Filter.Should().Be(Selector.CardsIn(ZoneType.Graveyard,
            ObjectFilter.OwnedByYou & ((ObjectFilter.Is(creature) & ObjectFilter.Is(CardType.Creature))
                | (ObjectFilter.Is(CardSubtype.Ugin) & ObjectFilter.Is(CardType.Planeswalker)))));
        frame.Effect.Should().Be(new EffectDef.ReturnCardFromGraveyard(0));
        DefinitionSource.Write(card).Should().Contain("Selector.CardsIn(ZoneType.Graveyard, (ObjectFilter.OwnedByYou & ((")
            .And.Contain($"ObjectFilter.Is(CardSubtype.{creature}) & ObjectFilter.Is(CardType.Creature)")
            .And.Contain("ObjectFilter.Is(CardSubtype.Ugin) & ObjectFilter.Is(CardType.Planeswalker)");
    }

    [Theory]
    [InlineData("Dragon creature card", "Dragon card")]
    [InlineData("Ugin planeswalker card", "Ugin card")]
    [InlineData("Ugin planeswalker card", "Karn planeswalker card")]
    [InlineData("Ugin planeswalker card", "card named Ugin")]
    [InlineData("or Ugin", "and Ugin")]
    [InlineData("your graveyard", "a graveyard")]
    [InlineData("your graveyard", "an opponent's graveyard")]
    [InlineData("Dragon creature card or Ugin planeswalker card", "Dragon creature card from your graveyard or Ugin planeswalker card")]
    [InlineData("your hand", "the battlefield")]
    [InlineData("{2}, ", "")]
    [InlineData("{2}", "{X}")]
    [InlineData("{T}, ", "")]
    [InlineData(", Sacrifice this land", "")]
    [InlineData("this land", "a land")]
    [InlineData("your hand.", "your hand. Activate only as a sorcery.")]
    public void LeavesOtherScopesAndPaymentsToTheirOwnReaders(string replace, string with)
    {
        var text = Line.Replace(replace, with, StringComparison.Ordinal);
        Family.Read(Land(text), text).Should().BeNull();
    }

    [Theory]
    [InlineData("Station\n4+ | ")]
    [InlineData("Station\n4+ — ")]
    [InlineData("Choose one —\n• ")]
    [InlineData("When this land enters, it gains “")]
    public void CannotDetachTheActivationFromAConditionOrGrant(string prefix)
    {
        var row = Land(prefix + Line + (prefix.EndsWith('“') ? "”" : ""));
        Family.Read(row, Line).Should().BeNull();
        Family.Read(row, prefix + Line).Should().BeNull();
    }

    [Fact]
    public void TheWriterCannotTurnANearbyTypedUnionIntoThePrintedFilter()
    {
        var target = GraveyardTargetPhrase.Of(CardSubtype.Dragon);
        var other = target with
        {
            Filter = Selector.CardsIn(ZoneType.Graveyard,
                ObjectFilter.OwnedByYou & (ObjectFilter.Is(CardSubtype.Dragon) | ObjectFilter.Is(CardSubtype.Ugin))),
        };
        TargetSpecSource.TryWrite(other).Should().BeNull();
        var unsupported = target with { Filter = Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.Is(CardType.Creature)) };
        var act = () => new ActivatedAbilityDef(default, Seq.Of(unsupported), new EffectDef.ReturnCardFromGraveyard(0), TimingDef.AnyTime);
        act.Should().Throw<ArgumentException>();
    }

    private static CardEntity Land(string text) => Row("Zz Fixture Sanctuary", "Land", text, cost: null, power: null, toughness: null);
}
