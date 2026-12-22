using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>A proved plain Partner line needs its keyword marker on the built card, and the marker proves no other
/// partner ability (CR 702.124a, 702.124f). The records here are the test's own.</summary>
[Trait("Category", "Guard")]
public sealed class ConstructedPartnerTests
{
    [Fact]
    public void ThePlainLine_NeedsItsMarker() => Check("Rograkh, Son of Rohgahh", (_, check, abilities) =>
    {
        check(abilities).Should().BeEmpty();
        check([.. abilities.Where(a => a is not KeywordAbility { Keyword: "Partner" })])
            .Should().ContainSingle().Which.Should().Contain("no installed Partner occurrence");
    });

    [Theory]
    [InlineData("Evie Frye")]                 // Partner with [name]
    [InlineData("Cecily, Haunted Mage")]      // Partner—Friends forever
    public void TheMarker_ProvesNoOtherPartnerAbility(string name) => Check(name, (card, check, abilities) =>
    {
        IAbility[] marked = [.. abilities.Where(a => a is not KeywordAbility { Keyword: "Partner" }),
            new KeywordAbility("Partner", card, card.Owner!)];
        check(marked).Should().ContainSingle().Which.Should().Contain("the keyword Partner has no comparison");
    });

    // Only the card's partner line is claimed as proved, so only it is compared.
    private static void Check(string name,
        Action<Majik.Core.Cards.Card, Func<IReadOnlyList<IAbility>, IEnumerable<string>>, IReadOnlyList<IAbility>> test)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        NamedDeckBuild.Visit([row], (_, _, built, _) =>
        {
            var card = Assert.IsAssignableFrom<Majik.Core.Cards.Card>(built);
            var record = new CardRecord(row.Name, "", [.. PrintedLines.Of(row).Select(line => new CardRecordLine(line.Number,
                line.RecordText.StartsWith("Partner", StringComparison.Ordinal) ? ["a game"] : [], line.RecordText))]);
            record.Lines.Should().ContainSingle(line => line.IsProved);
            test(card, abilities => ConstructedTriggers.Check(row, card, record, new HashSet<IAbility>(), abilities: abilities).Problems,
                card.AbilitiesOfEveryFace);
        });
    }
}
