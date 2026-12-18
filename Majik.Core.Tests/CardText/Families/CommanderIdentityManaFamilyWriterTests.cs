using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class CommanderIdentityManaFamilyWriterTests
{
    private static readonly CommanderIdentityManaFamily Family = new();

    private static readonly TapManaDef Frame = new(default, Set: new ManaOutputSet.CommanderIdentity());

    [Theory]
    [InlineData("Command Tower")]
    [InlineData("Arcane Signet")]
    public void TheGeneratorWritesTheReadSet(string name)
    {
        var row = Pool(name);
        var line = PrintedLines.Of(row).Single(l => Family.Read(row, l.RecordText) is not null);
        var reading = Family.Read(row, line.RecordText)!;
        reading.Parameters.Should().Be("identity");
        Family.TryRender(reading).Should().Be(line.RecordText);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);

        Family.Define(reading)!.Value.Should().Equal(Frame);
        var card = Written(row);
        card.Definition.Faces[0].Abilities.Should().Contain(Frame);
        DefinitionSource.Write(card).Should().Contain(
            ".WithAbility(new TapManaDef(default, Set: new ManaOutputSet.CommanderIdentity()))").And.NotContain(line.Text);
    }

    // Each of these prints the clause in a line of its own, beside lines that are another family's or no family's.
    [Theory]
    [InlineData("Commander's Sphere")]
    [InlineData("Hidden Hideout")]
    public void AClauseBesideOtherLines_IsReadOnItsOwn_AndTheCardStaysRefused(string name)
    {
        var row = Pool(name);
        PrintedLines.Of(row).Where(l => Family.Read(row, l.RecordText) is not null).Should().ContainSingle()
            .Which.Text.Should().Be("{T}: Add one mana of any color in your commander's color identity.");
        Refused(row).Should().NotBeEmpty();
    }

    // The rider is part of the line: Opal Palace's is no whole line of this family. Path of Ancestry's is read by
    // commander-identity-scry-mana (#5003), not by this one.
    [Theory]
    [InlineData("Opal Palace")]
    public void ALineWithARider_IsNotRead(string name)
    {
        var row = Pool(name);
        PrintedLines.Of(row).Where(l => Family.Read(row, l.RecordText) is not null).Should().BeEmpty();
        Refused(row).Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("{1}, {T}: Add one mana of any color in your commander's color identity.")]
    [InlineData("{T}, Pay 1 life: Add one mana of any color in your commander's color identity.")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity. If you spend this mana to cast your commander, it enters with a number of additional +1/+1 counters on it equal to the number of times it's been cast from the command zone this game.")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a creature spell that shares a creature type with your commander, scry 1.")]
    [InlineData("{T}: Add two mana of any one color in your commander's color identity.")]
    [InlineData("{T}: Add one mana of any color in your commanders' color identity.")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity")]
    [InlineData("{T}: Add one mana of any type in your commander's color identity.")]
    [InlineData("{T}: Add one mana of any color in an opponent's commander's color identity.")]
    [InlineData("{T}: Add one mana of any color that a land you control could produce.")]
    [InlineData("{T}: Add one mana of any color.")]
    [InlineData("{T}: Add {C}.")]
    [InlineData("Sacrifice this artifact: Add one mana of any color in your commander's color identity.")]
    public void NeighboringLinesAreRefused(string line) => Family.Read(Row("Zz Fixture", text: line), line).Should().BeNull();

    [Theory]
    [InlineData("")]
    [InlineData("any color")]
    [InlineData("identity ")]
    [InlineData("Identity")]
    [InlineData("identity;colors")]
    public void NoncanonicalParametersNeitherPrintNorDefine(string parameters)
    {
        var reading = new LineReading("commander-identity-mana", parameters);
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
    }

    [Fact]
    public void AReadingWithASelfOrARest_IsNoDefinition()
    {
        var reading = new LineReading("commander-identity-mana", "identity");
        Family.Define(reading).Should().NotBeNull();
        Family.Define(reading with { Self = WholeLineFamily.OwnName }).Should().BeNull();
        Family.Define(reading with { Rest = "x" }).Should().BeNull();
        Family.Define(reading with { Family = "could-produce-mana" }).Should().BeNull();
    }

    [Fact]
    public void OnlyTheExactFrameIsWritten()
    {
        var writer = (IAbilitySourceWriter)Family;
        writer.TryWriteAbility(Frame, "First").Should().NotBeNull().And.Be(writer.TryWriteAbility(Frame, "Second"));
        TapManaDef[] mutants =
        [
            Frame with { Outputs = Seq.Of("{G}") },
            Frame with { Price = new CostDef.Mana("{1}") },
            Frame with { DamageToController = 1 },
            Frame with { Set = null },
            Frame with { Set = new ManaOutputSet.CouldProduce(ReflectedLands.YouControl, ColorsOnly: true) },
        ];
        foreach (var mutant in mutants) writer.TryWriteAbility(mutant, "First").Should().BeNull(mutant.ToString());
    }

    // The set the other family writes is not this family's to write.
    [Fact]
    public void TheCouldProduceFrame_IsNotWrittenHere() =>
        ((IAbilitySourceWriter)Family).TryWriteAbility(
            new TapManaDef(default, Set: new ManaOutputSet.CouldProduce(ReflectedLands.YouControl, ColorsOnly: false)), "First")
            .Should().BeNull();
}
