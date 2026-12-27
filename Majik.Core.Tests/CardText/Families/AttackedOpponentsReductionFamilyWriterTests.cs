using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class AttackedOpponentsReductionFamilyWriterTests
{
    private const string Clause = "This spell costs {1} less to cast for each opponent you attacked this turn.";
    private static readonly AttackedOpponentsReductionFamily Family = new();

    [Theory]
    [InlineData("Fast Forward", "1")]
    [InlineData("Own the Day", "1;Battlefront")]
    public void BothPrintedFormsRoundTripAndWriteTheSameFrame(string card, string parameters)
    {
        var row = Pool(card);
        var line = Assert.Single(PrintedLines.Of(row), printed => printed.Number == 1);
        var reading = Assert.IsType<LineReading>(Family.Read(row, line));
        Assert.Equal(parameters, reading.Parameters);
        Assert.Equal(line.RecordText, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), row));
        var frame = Assert.IsType<CostModifierDef>(Assert.Single(Family.Define(reading)!.Value));
        Assert.Equal(CostModifierFamily.AttackedOpponentsReduction(1), frame);
        var writer = (IAbilitySourceWriter)Family;
        Assert.Contains("Amount: new CostAmount.OpponentsAttackedThisTurn()", writer.TryWriteAbility(frame, card)!.Value.Call);
        Assert.Null(writer.TryWriteAbility(frame with { Pips = new(Red: 1) }, card));
    }

    [Theory]
    [InlineData(Clause, true)]
    [InlineData("This spell costs {2} less to cast for each opponent you attacked this turn.", true)]
    [InlineData("This spell costs {0} less to cast for each opponent you attacked this turn.", false)]
    [InlineData("This spell costs {01} less to cast for each opponent you attacked this turn.", false)]
    [InlineData("This spell costs {R} less to cast for each opponent you attacked this turn.", false)]
    [InlineData("This spell costs {1} less to cast for each opponent you attacked this combat.", false)]
    [InlineData("This spell costs {1} less to cast for each opponent you attacked this turn. Draw a card.", false)]
    public void OnlyTheCompleteGenericReductionIsRead(string text, bool expected)
    {
        var node = new CostModifierFamily();
        var frame = node.Read(new Phrase(text), null!);
        Assert.Equal(expected, frame is not null);
        Assert.Equal(expected, Family.Read(null, text) is not null);
        if (frame is not null) Assert.Equal(text, node.Render(frame, null!));
    }
}
