using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "Unit tests of the Backup reader and the writer of its frame")]
public sealed class BackupFamilyTests
{
    private readonly BackupFamily _family = new();

    private static CardEntity Card(string text, string types = "Creature — Bird", string layout = "normal") =>
        Row("Fixture", typeLine: types, text: text, layout: layout);

    [Theory]
    [InlineData("Backup 1\nFlying", "Backup 1", "1", "Flying")]
    [InlineData("Backup 2 (Reminder text.)\nTrample", "Backup 2", "2", "Trample")]
    [InlineData("Backup 1\nFlying, first strike, lifelink", "Backup 1", "1", "Flying;First strike;Lifelink")]
    [InlineData("Flash\nBackup 1\nHexproof", "Backup 1", "1", "Hexproof")]
    [InlineData("Backup 1, backup 1, backup 1\nTrample", "Backup 1, backup 1, backup 1", "1;1;1", "Trample")]
    [InlineData("Backup 1\nTrample\nVigilance", "Backup 1", "1", "Trample;Vigilance")]
    [InlineData("Backup 1\nBackup 2\nFlying", "Backup 1", "1", "Flying")]
    public void ReadsTheNumbersAndTheAbilitiesPrintedBelow(string text, string line, string numbers, string granted)
    {
        var row = Card(text);
        var printed = PrintedLines.Of(row).First(l => l.RecordText == line).RecordText;

        var reading = _family.Read(row, printed);

        reading.Should().NotBeNull();
        reading!.Parameters.Should().Be(numbers);
        reading.Rest.Should().Be(granted);
        _family.TryRender(reading).Should().Be(line, "only the backup paragraph is this line");
        _family.Uncite(_family.Cite(reading), row).Should().Be(reading);
    }

    [Theory]
    [InlineData("Backup 1")]                                        // nothing below it to give
    [InlineData("Flying\nBackup 1")]                                // the flying is above
    [InlineData("Backup 1\nBackup 2")]                              // only backup below it (CR 702.165a)
    [InlineData("Backup 1\nThis creature can't be blocked by creatures with power 2 or less.")]
    [InlineData("Backup 1\nFlying\nWhen this creature dies, draw a card.")]   // a suffix only partly readable
    [InlineData("Backup 1\nFlying, ward {2}")]
    [InlineData("Backup 0\nFlying")]
    [InlineData("Backup 01\nFlying")]
    [InlineData("Backup +1\nFlying")]
    [InlineData("Backup X\nFlying")]
    [InlineData("Backup 2147483648\nFlying")]
    [InlineData("Backup 1, 1\nFlying")]
    [InlineData("Backup 1, Backup 1\nFlying")]
    [InlineData("Backup 1 and draw a card\nFlying")]
    [InlineData("Creatures you control have backup 1.\nFlying")]
    public void DeclinesTheWholeClaim(string text)
    {
        var row = Card(text);
        PrintedLines.Of(row).Should().OnlyContain(line => _family.Read(row, line.RecordText) == null);
    }

    [Theory]
    [InlineData("Artifact")]
    [InlineData("Sorcery")]
    [InlineData("Creature — Bird // Creature — Fish")]
    public void ReadsOnlyAOneFacedCreature(string types) =>
        _family.Read(Card("Backup 1\nFlying", types), "Backup 1").Should().BeNull();

    [Fact]
    public void DeclinesALevelBandLine()
    {
        var row = Card("Level up {1}\nLEVEL 2-3\n3/3\nBackup 1\nFlying", layout: "leveler");
        _family.Read(row, "Backup 1").Should().BeNull();
    }

    [Theory]
    [InlineData("family:backup(0)")]
    [InlineData("family:backup(02)")]
    [InlineData("family:backup(1;)")]
    [InlineData("family:backup(1; 2)")]
    [InlineData("family:backup(1) trailing")]
    public void RejectsMalformedCitations(string citation) =>
        _family.Uncite(citation, Card("Backup 1\nFlying")).Should().BeNull();

    [Fact]
    public void ACitationIsNotRestoredFromACardWithOtherNumbers() =>
        _family.Uncite("family:backup(2)", Card("Backup 1\nFlying")).Should().BeNull();

    [Fact]
    public void ARenderedReadingKeepsNothingOfAnAlteredSuffix()
    {
        var reading = _family.Read(Card("Backup 1\nFlying"), "Backup 1")!;
        _family.Define(reading with { Rest = "Flying;Ward" }).Should().BeNull();
        _family.Define(reading with { Rest = "" }).Should().BeNull();
        _family.Define(reading with { Rest = null }).Should().BeNull();
    }

    [Fact]
    public void DefinesOneTargetedEntryAbilityForEachInstance_InPrintedOrder()
    {
        var row = Card("Backup 2, backup 1\nFlying, lifelink");
        var reading = _family.Read(row, "Backup 2, backup 1")!;

        var abilities = _family.Define(reading)!.Value;
        abilities.OfType<AbilityDef.Keyword>().Select(k => (k.Name, k.Value)).Should().Equal(("Backup", (int?)2), ("Backup", (int?)1));
        var frames = abilities.OfType<TriggeredAbilityDef>().ToArray();

        frames.Should().HaveCount(2);
        frames.Select(f => ((EffectDef.Backup)f.Effect).Count).Should().Equal(2, 1);
        foreach (var frame in frames)
        {
            frame.When.Should().Be(new TriggerDef.EntersSelf());
            frame.Targets.Should().ContainSingle().Which.Should().Be(Majik.Core.Targeting.TargetSpec.CreaturePermanent);
            ((EffectDef.Backup)frame.Effect).Abilities.OfType<AbilityDef.Keyword>().Select(k => k.Name)
                .Should().Equal("Flying", "Lifelink");
        }
    }

    [Fact]
    public void WritesTheGeneratedDefinition()
    {
        var row = Card("Backup 1 (Reminder text.)\nFlying, first strike");

        var source = FileOf(row);

        source.Should().Contain("new EffectDef.Backup(1, Seq.Of<AbilityDef>(new AbilityDef.Keyword(\"Flying\"), "
            + "new AbilityDef.Keyword(\"First strike\")))")
            .And.Contain("Seq.Of(TargetSpec.CreaturePermanent)")
            .And.Contain(".WithKeyword(\"Flying\")").And.Contain(".WithKeyword(\"First strike\")");
        FileOf(row).Should().Be(source);
    }
}
