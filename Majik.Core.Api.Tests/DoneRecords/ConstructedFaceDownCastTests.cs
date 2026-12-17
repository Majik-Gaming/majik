using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>#5977 — a proved morph line needs the keyword marker and the price on the built card (CR 702.37a). No
/// record claims one until the morph family (#5981), so the record here is the test's own.</summary>
[Trait("Category", "Guard")]
public sealed class ConstructedFaceDownCastTests
{
    [Theory]
    [InlineData("ability", "no installed face-down cast ability for {1}{U}")]
    [InlineData("price", "no installed face-down cast ability for {1}{U}")]
    [InlineData("marker", "no installed Morph occurrence")]
    public void AMorphLineMustInstallItsMarkerAndItsPrintedPrice(string changed, string message)
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Willbender")!;
        NamedDeckBuild.Visit([row], (_, _, built, _) =>
        {
            var card = Assert.IsAssignableFrom<Majik.Core.Cards.Card>(built);
            // Line 1 is the morph line; line 2 is left unproved, so only the morph line is compared.
            var lines = PrintedLines.Of(row);
            var record = new CardRecord(row.Name, "",
                [new(0, [], lines[0].RecordText), new(1, ["a game"], lines[1].RecordText)]);
            var abilities = card.AbilitiesOfEveryFace;
            var live = abilities.OfType<FaceDownCastAbility>().Should().ContainSingle().Which;
            var found = ConstructedTriggers.Check(row, card, record, new HashSet<IAbility>());
            found.Problems.Should().BeEmpty();
            found.Compared.Should().ContainKey("face-down cast");

            var installed = changed switch
            {
                "ability" => abilities.Where(a => !ReferenceEquals(a, live)),
                "price" => abilities.Where(a => !ReferenceEquals(a, live)).Append(new FaceDownCastAbility(card, card.Owner!,
                    new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{1}{R}")))),
                _ => abilities.Where(a => a is not KeywordAbility { Keyword: "Morph" }),
            };

            ConstructedTriggers.Check(row, card, record, new HashSet<IAbility>(), abilities: installed.ToArray())
                .Problems.Should().ContainSingle().Which.Should().Contain(message);
        });
    }
}
