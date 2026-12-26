using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Services;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class LinkedCreatureTypeCopyWriterTests
{
    private static readonly LinkedCreatureTypeCopyFamily Family = new();
    private const string Choose = LinkedCreatureTypeCopyFamily.ChooseType;
    private const string Copy = LinkedCreatureTypeCopyFamily.CopySpell;
    private const string Text = Choose + "\n" + Copy;

    [Fact]
    public void TheChoiceAndCastCopyRoundTripWithTheSameLink()
    {
        var card = Row(Text);
        var frames = PrintedLines.Of(card).Where(line => line.Number > 0).Select(line =>
        {
            var reading = Assert.IsType<LineReading>(Family.Read(card, line));
            Assert.Equal(line.Text, Family.TryRender(reading));
            Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
            var frame = Assert.Single(Family.Define(reading)!.Value);
            Assert.StartsWith("WithAbility(", AbilitySource.Write(card.Name, 0, frame, AbilitySource.Writers).Call);
            return frame;
        }).ToArray();

        Assert.Equal(ChoiceSlot.CreatureType, Assert.IsType<AsEntersChoiceDef>(frames[0]).Slot);
        var copier = Assert.IsType<TriggeredAbilityDef>(frames[1]);
        Assert.Equal(new LinkDef.Chosen(ChoiceSlot.CreatureType), Assert.Single(copier.Reads));
        Assert.IsType<TriggerDef.SpellCastOfChosenCreatureType>(copier.When);
        var effect = Assert.IsType<EffectDef.CopySpell>(copier.Effect);
        Assert.IsType<SpellCopySubject.TriggeringCast>(effect.Subject);
        Assert.Equal(SpellCopyTargetPolicy.Keep, effect.Policy);
        Assert.False(copier.Optional);
    }

    [Theory]
    [InlineData("a spell", "a creature spell")]
    [InlineData("you cast", "a player casts")]
    [InlineData("copy that spell.", "you may copy that spell.")]
    [InlineData("copy that spell.", "copy that spell. You may choose new targets for the copy.")]
    [InlineData("a creature type.", "a color.")]
    public void AChangedChoiceQualifierOrCopyInstructionDoesNotClaimEitherLine(string from, string to)
    {
        var card = Row(Text.Replace(from, to, StringComparison.Ordinal));
        foreach (var line in PrintedLines.Of(card))
            Assert.Null(Family.Read(card, line));
    }

    [Fact]
    public void ThePartnershipRequiresOneUnconditionalEntryChoiceOnTheSameOrdinaryFace()
    {
        Assert.Null(Family.Read(Row(Copy), Copy));
        Assert.Null(Family.Read(Row(Choose), Choose));
        Assert.Null(Family.Read(Row(Choose + "\n" + Text), Copy));
        Assert.Null(Family.Read(Row(Text, type: "Artifact"), Copy));
        Assert.Null(Family.Read(Row(Text, layout: "room"), Copy));
        Assert.Null(Family.Read(Row(Choose + "\nStation\n10+ | " + Copy), Choose));
    }

    [Fact]
    public void TheWriterRequiresTheCopyToBeTheTopLevelEffectThatCapturesTheCast()
    {
        var copy = new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.Keep);
        var when = new TriggerDef.SpellCastOfChosenCreatureType();
        var nested = new TriggeredAbilityDef(when, new EffectDef.Sequence(Seq.Of<EffectDef>(
            copy, new EffectDef.Draw(QuantityDef.Of(1)))));

        Assert.Null(TriggeredLineFamily.SourceOf(nested, new DefinitionSourceWriter("Fixture")));
    }

    private static CardEntity Row(string text, string type = "Enchantment", string? layout = null) =>
        new() { Name = "Fixture", TypeLine = type, OracleText = text, Layout = layout };
}
