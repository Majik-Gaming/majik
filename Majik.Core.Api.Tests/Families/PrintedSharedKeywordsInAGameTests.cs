using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("The printed lists have distinct lengths, recipient forms and timing.")]
public sealed partial class PrintedSharedKeywordsInAGameTests
{
    private const string Effort = "Concerted Effort";
    private const string Odric = "Odric, Lunarch Marshal";
    private const string Myriarch = "Majestic Myriarch";
    private const string Orator = "Thunderous Orator";
    private const string Bleeding = "Bleeding Effect";

    [Theory]
    [InlineData("has trample. The same is true for flying", "trample", 2)]
    [InlineData("has flying. The same is true for vigilance and trample", "flying", 3)]
    [InlineData("has vigilance. The same is true for trample, fear, and flying", "vigilance", 4)]
    public void TheFirstKeywordAndTheOrderOfTheRestAreData(string ending, string first, int count)
    {
        var line = $"{EachStepEventGame.Upkeep}, creatures you control gain {first} until end of turn if a creature you control {ending}.";
        var card = new CardEntity { Name = "Sharing fixture", TypeLine = "Enchantment", OracleText = line };
        var frame = Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, card, out var session));
        Assert.Equal(count, Assert.IsType<EffectDef.ShareKeywords>(frame.Effect).Families.Count);
        Assert.Equal(line, session.Render(NodeKind.Ability, frame));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData(Effort, 1, 8)]
    [InlineData(Odric, 1, 13)]
    [InlineData(Myriarch, 2, 12)]
    [InlineData(Orator, 2, 8)]
    public void ThePrintedLineRoundTripsWithoutAnInterveningIf(string name, int number, int count)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(card).Single(line => line.Number == number);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        var frame = Assert.IsType<TriggeredAbilityDef>(TriggeredLineFamily.Frame(reading));
        Assert.Null(frame.If);
        Assert.Equal(count, Assert.IsType<EffectDef.ShareKeywords>(frame.Effect).Families.Count);
        Assert.Equal(line.RecordText, Grammar.Engine.Start().Render(NodeKind.Ability, frame));
    }
}
