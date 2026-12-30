using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class PumpActivationFamilyWriterTests
{
    private static readonly PumpActivationFamily Family = new();

    [Theory]
    [InlineData("Cabal Torturer", "target")]
    [InlineData("Elvish Herder", "target")]
    [InlineData("Flowstone Thopter", "self")]
    [InlineData("Dauntless Escort", "group")]
    [InlineData("Swarm Guildmage", "group")]
    [InlineData("Drana, Kalastria Bloodchief", "target")]
    public void TheGeneratorWritesTheExactFrame(string name, string partition)
    {
        var row = Pool(name);
        var (line, reading) = PrintedLines.Of(row)
            .Select(l => (l, Reading: Family.Read(row, l.RecordText)))
            .First(hit => hit.Reading is not null);
        PumpActivationFamily.PartitionOf(reading!).Should().Be(partition);
        Family.TryRender(reading!).Should().Be(line.RecordText);
        Family.Uncite(Family.Cite(reading!), row).Should().Be(reading);

        var ability = Family.Define(reading!)!.Value[0];
        AbilitySource.PrintedLine(ability, out var labelOnly).Should().Be(line.Text);
        labelOnly.Should().BeFalse();
        var writer = (IAbilitySourceWriter)Family;
        writer.TryWriteAbility(ability, row.Name)!.Value.Call
            .Should().StartWith("WithAbility(new ActivatedAbilityDef(").And.NotContain(line.Text);
    }

    // Each refused line is the claimed one with one thing changed, so each refusal is what refuses it.
    [Theory]
    [InlineData("until end of turn.", "until your next turn.")]
    [InlineData("until end of turn.", "until end of turn. Draw a card.")]
    [InlineData("until end of turn.", "until end of turn. Activate only if you own a card in exile.")]
    [InlineData("{1}:", "{X}:")]
    [InlineData("{1}:", "Boast — {1}:")]
    [InlineData("{1}:", "{1}, Sacrifice this creature:")]
    [InlineData("{1}:", "{1}, Sacrifice two creatures:")]
    [InlineData("{1}:", "{1}, Tap an untapped creature you control:")]
    [InlineData("flying", "protection from red")]
    [InlineData("flying", "prowess")]
    public void ANeighborOfASelfChangeIsRefused(string printed, string changed) =>
        Refuses("{1}: This creature gets +1/+1 and gains flying until end of turn.", printed, changed);

    // CR 107.3a: an X change is read only where the price pays X, at one target.
    [Theory]
    [InlineData("{X}{B}{B}:", "{2}{B}{B}:")]
    [InlineData("Target creature", "Creatures your opponents control")]
    [InlineData("and this creature gets +X/+0", "and creatures you control get +X/+0")]
    public void ANeighborOfAnXChangeIsRefused(string printed, string changed) =>
        Refuses("{X}{B}{B}: Target creature gets -0/-X until end of turn and this creature gets +X/+0 until end of turn.", printed, changed);

    [Theory]
    [InlineData("Target creature", "Up to one target creature")]
    [InlineData("Target creature", "Enchanted creature")]
    [InlineData("Target creature", "Target attacking creature")]
    [InlineData("flying", "protection from red")]
    public void ANeighborOfATargetedChangeIsRefused(string printed, string changed) =>
        Refuses("{1}: Target creature gets +1/+1 and gains flying until end of turn.", printed, changed);

    [Theory]
    [InlineData("+1/+1", "+X/+X")]
    [InlineData("Creatures you control", "Attacking creatures")]
    [InlineData("flying", "flying until end of turn and can't block")]
    public void ANeighborOfAGroupChangeIsRefused(string printed, string changed) =>
        Refuses("{1}: Creatures you control get +1/+1 and gain flying until end of turn.", printed, changed);

    // CR 400.7, 613: only a creature has its power changed by its own line.
    [Theory]
    [InlineData("Artifact")]
    [InlineData("Instant")]
    public void APowerChangeOfASourceThatIsNoCreatureIsRefused(string typeLine)
    {
        const string line = "{1}: This artifact gets +1/+1 and gains flying until end of turn.";
        Family.Read(Row("Zz Fixture", typeLine, line), line).Should().BeNull();
    }

    private static void Refuses(string claimed, string printed, string changed)
    {
        Family.Read(Row("Zz Fixture", text: claimed), claimed).Should().NotBeNull();
        claimed.Should().Contain(printed);
        var near = claimed.Replace(printed, changed, StringComparison.Ordinal);
        Family.Read(Row("Zz Fixture", text: near), near).Should().BeNull();
    }
}
