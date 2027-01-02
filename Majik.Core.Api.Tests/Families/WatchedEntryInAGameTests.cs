using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The entries of the watched events (CR 603.2, 603.6a): which lines the product claims. Their games are those of
/// <see cref="WatchedDeathInAGameTests"/>, one set for every event of the product.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class WatchedEntryInAGameTests
{
    [Theory]
    [InlineData("Champion of the Perished")]
    [InlineData("Youthful Valkyrie")]
    [InlineData("Reckless Fireweaver")]
    [InlineData("Corpse Knight")]
    [InlineData("Vengeful Dead")]
    [InlineData("Pitiless Plunderer")]
    public void TheProductClaimsTheLine(string card)
    {
        var proof = new TriggeredLineProof();

        FamilyRegistry.LineFamily(TriggeredLineFamily.FamilyName).LinesOf(card)
            .Select(found => proof.PartitionOf(found.Reading))
            .Should().Contain(WatchedEventPartition.Name);
    }

    // CR 603.2: a word the records do not carry, or an instruction outside the closed list, keeps the line out of the
    // product: it is refused, or an older rule had it already ("draw four cards").
    [Theory]
    [InlineData("Whenever an artifact you control enters, this creature deals 1 damage to each opponent.", true)]
    [InlineData("Whenever another creature you control enters, each opponent loses 1 life.", true)]
    [InlineData("Whenever another creature enters under an opponent's control, that player loses 1 life.", false)]
    [InlineData("Whenever a nontoken artifact you control enters, if you have 10 or more life, investigate.", true)]
    [InlineData("Whenever an artifact you control enters, if you have 10 or more life, investigate.", false)]
    [InlineData("When a creature enters, investigate.", false)]
    [InlineData("Whenever a creature you control enters from a graveyard, investigate.", false)]
    [InlineData("Whenever a creature you control of the chosen type enters, investigate.", false)]
    [InlineData("Whenever a face-down creature you control enters, investigate.", false)]
    [InlineData("Whenever one or more creatures you control enter, put a +1/+1 counter on it.", false)]
    [InlineData("Whenever an artifact you control enters, draw a card, then discard a creature card at random.", false)]
    [InlineData("When this creature enters, target player draws a card and loses 1 life.", false)]
    [InlineData("When this creature enters, target player mills two cards. You gain 2 life.", false)]
    [InlineData("At the beginning of your upkeep, each player draws a card and loses 1 life.", false)]
    [InlineData("Whenever an artifact you control enters, put a charge counter on ~.", false)]
    [InlineData("Whenever an artifact you control enters, ~ deals 0 damage to each opponent.", false)]
    [InlineData("Whenever an artifact you control enters, draw four cards.", false)]
    [InlineData("Whenever an artifact you control enters, create three Treasure tokens.", false)]
    [InlineData("Whenever a creature you control enters, it deals 1 damage to each opponent.", false)]
    public void ALineTheRecordsDoNotCarryIsRefusedWhole(string line, bool claimed)
    {
        var card = new CardEntity { Name = "Fixture Watcher", TypeLine = "Creature", OracleText = line };
        var reading = new TriggeredLineFamily().Read(card, line);
        (reading is not null && new TriggeredLineProof().PartitionOf(reading) == WatchedEventPartition.Name)
            .Should().Be(claimed, line);
    }
}
