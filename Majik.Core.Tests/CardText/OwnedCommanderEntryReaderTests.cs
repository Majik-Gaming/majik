using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class OwnedCommanderEntryReaderTests
{
    private static CardEntity Printed() => EmbeddedCardRepository.Shared.GetByName("Hellkite Courser")!;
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
        Assert.IsType<EffectDef.MayPutOwnedCommander>(frame.Effect);
        Assert.False(frame.Optional);
        Assert.Equal(OwnedCommanderEntryPartition.Name, TriggeredLinePartition.OwnerOf(frame)?.Id);
        Assert.NotNull(((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name));
    }

    [Theory]
    [InlineData("you own", "you control")]
    [InlineData("onto the battlefield", "into your hand")]
    [InlineData("from the command zone", "from your graveyard")]
    [InlineData("the next end step", "your next end step")]
    [InlineData("It gains haste. ", "")]
    [InlineData("this creature enters", "this creature attacks")]
    public void ReadingRequiresTheCompleteSupportedInstruction(string words, string replacement)
    {
        var row = Printed();
        var altered = Ability(row).Replace(words, replacement, StringComparison.Ordinal);
        Assert.Null(Grammar.Engine.Start(row).Read<TriggeredAbilityDef>(NodeKind.Ability, new Phrase(altered, row)));
        Assert.Null(new TriggeredLineFamily().Read(row, altered));
    }
}
