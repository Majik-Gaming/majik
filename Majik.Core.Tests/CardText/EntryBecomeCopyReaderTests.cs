using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class EntryBecomeCopyReaderTests
{
    private static CardEntity Printed() => EmbeddedCardRepository.Shared.GetByName("Sarkhan, Soul Aflame")!;
    private static string Ability(CardEntity row) => row.OracleText!.Split('\n')[1].Trim();

    [Fact]
    public void TheWholeInstructionRoundTripsAndOwnsItsFrame()
    {
        var row = Printed();
        var line = Ability(row);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        Assert.Equal(line, family.TryRender(reading));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        var effect = Assert.IsType<EffectDef.BecomeCopyOfTriggeringPermanent>(frame.Effect);
        Assert.Equal("Sarkhan", effect.PrintedReference);
        Assert.Equal(row.Name, effect.Except!.Name);
        Assert.True(frame.Optional);
        Assert.Equal(EntryBecomeCopyPartition.Name, TriggeredLinePartition.OwnerOf(frame)?.Id);
        Assert.NotNull(((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name));
    }

    [Theory]
    [InlineData("its name is Sarkhan, Soul Aflame", "its name is Sarkhan")]
    [InlineData("its name is Sarkhan, Soul Aflame", "its name is Lazav, Dimir Mastermind")]
    [InlineData("in addition to its other types", "and has \"Flying\"")]
    [InlineData("until end of turn", "until your next turn")]
    [InlineData("you may have Sarkhan", "you may have target creature")]
    [InlineData("you may have Sarkhan", "have Sarkhan")]
    [InlineData("Whenever a Dragon you control enters", "Whenever another Dragon you control enters")]
    [InlineData("you control", "an opponent controls")]
    public void ReadingRequiresTheCompleteSupportedInstruction(string words, string replacement)
    {
        var row = Printed();
        var altered = Ability(row).Replace(words, replacement, StringComparison.Ordinal);
        Assert.NotEqual(Ability(row), altered);
        Assert.Null(new TriggeredLineFamily().Read(row, altered));
    }
}
