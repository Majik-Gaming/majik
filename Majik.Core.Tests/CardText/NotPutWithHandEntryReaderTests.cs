using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class NotPutWithHandEntryReaderTests
{
    private const string Line = "Whenever another permanent you control enters, if it wasn't put onto the battlefield with this "
        + "ability, you may put a permanent card with equal or lesser mana value from your hand onto the battlefield.";

    [Fact]
    public void ThePrintedLineReadsRendersWritesAndInstalls()
    {
        var row = Row(Line);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, Line));
        Assert.Equal(Line, family.TryRender(reading));

        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        var entry = Assert.IsType<TriggerDef.ObjectEnters>(frame.When);
        Assert.True(entry.NotPutWithThisAbility && entry.Another);
        var source = TriggeredLineFamily.SourceOf(frame, new DefinitionSourceWriter("Fixture Spirit"));
        Assert.Contains("NotPutWithThisAbility = true", source);
        Assert.Contains("new QuantityDef.TriggeringPermanentManaValue()) { StampsEntry = true }", source);
        Assert.True(OracleTriggeredAbilityBinder.InstallsFrame(row, Line));
    }

    [Theory]
    [InlineData("another permanent", "a permanent")]
    [InlineData("you control enters", "enters")]
    [InlineData("another permanent", "another creature")]
    [InlineData("if it wasn't put onto the battlefield with this ability, ", "")]
    [InlineData("with this ability", "with a spell")]
    [InlineData("you may put", "put")]
    [InlineData("permanent card", "creature card")]
    [InlineData("equal or lesser", "lesser")]
    [InlineData("your hand", "your graveyard")]
    public void UnsupportedVariantsStayUnread(string words, string replacement)
    {
        var line = Line.Replace(words, replacement, StringComparison.Ordinal);
        var row = Row(line);
        Assert.Null(new TriggeredLineFamily().Read(row, line));
        Assert.False(OracleTriggeredAbilityBinder.InstallsFrame(row, line));
    }

    // A frame that stamps or bounds differently has no game of its own: no broader partition may prove it.
    [Fact]
    public void AFrameThePartitionDoesNotAcceptIsNotProved()
    {
        var bound = new QuantityDef.TriggeringPermanentManaValue();
        var any = new CostSpellFilter.PermanentCard();
        var another = new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Any, Another: true);
        var flagged = another with { NotPutWithThisAbility = true };
        TriggeredAbilityDef[] frames =
        [
            new(another, new EffectDef.MayPutFromHand(any, bound)),
            new(flagged, new EffectDef.MayPutFromHand(any, bound)),
            new(another, new EffectDef.MayPutFromHand(any, bound) { StampsEntry = true }),
            new(flagged, new EffectDef.GainLife(QuantityDef.Of(1))),
        ];
        foreach (var frame in frames)
        {
            Assert.IsType<NotPutWithHandEntryPartition>(TriggeredLinePartition.OwnerOf(frame));
            Assert.Null(TriggeredLineFamily.ProofOf(frame));
        }
    }

    private static CardEntity Row(string line) => new()
    {
        Name = "Fixture Spirit", TypeLine = "Creature — Spirit", Layout = "normal",
        ManaCost = "{4}{G}{G}", Power = "6", Toughness = "6", OracleText = line,
    };
}
