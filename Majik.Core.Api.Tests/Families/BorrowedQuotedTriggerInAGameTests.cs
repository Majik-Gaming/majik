using Majik.Bot.Probes;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BorrowedQuotedTriggerInAGameTests
{
    private const string Grilka = "Grilka, Widowed Warrior";

    [Fact]
    public void ThePrintedEntryAndItsQuoteGenerateTogether()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Grilka)!;
        var printed = PrintedLines.Of(card).Single(line => line.Number == 1);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, printed));
        Assert.Equal("Grilka", reading.Self);
        Assert.Contains("Whenever this creature", reading.Parameters, StringComparison.Ordinal);
        Assert.Equal(printed.RecordText, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));

        var result = DefinitionGenerator.Generate(card);
        Assert.Empty(result.Refusals);
        Assert.IsType<GeneratedCard>(result.Card);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void GrilkaAndTheExistingTreasureTriggerArePlayable(int seats)
    {
        var repository = EmbeddedCardRepository.Shared;
        Assert.Empty(CardPlayability.RefusedIn([Grilka, "Prosperous Bandit"], repository, seats));
        var deck = new CommanderGateDeck("Borrowing fixture",
            [new(Grilka, 1, IsCommander: true), new("Mountain", 99)]);
        Assert.Empty(CommanderAdmission.Problems(deck, repository, seats));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheNewInstructionPlaysAsPartOfTheSharedEntryProduct(int seats)
    {
        using var game = Table(seats);
        var head = "When this creature enters";
        var words = BorrowedQuotedTriggerInstructionGame.WordsExample;
        var frame = TriggerProductGame.Frame(head, words);
        Assert.True(TriggerProductGame.Allowed(frame));
        await TriggerProductGame.Play(game, game.Bob, game.Alice, new SelfEntryEventGame(), head,
            new BorrowedQuotedTriggerInstructionGame(), words);
    }

    [Theory]
    [InlineData(" tapped ", " ")]
    [InlineData("to a player", "to a player or battle")]
    [InlineData("it gains trample", "it gains vigilance")]
    [InlineData("an opponent controls", "you control")]
    public void TheRowRefusesUnprovedWording(string printed, string instead)
    {
        var words = BorrowedQuotedTriggerInstructionGame.WordsExample.Replace(printed, instead, StringComparison.Ordinal);
        Assert.Null(TriggerProductGame.TryFrame("When this creature enters", words));
    }
}
