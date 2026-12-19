using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class CommanderIdentityScryManaFamilyWriterTests
{
    private static readonly CommanderIdentityScryManaFamily Family = new();

    private static TapManaDef Frame(int count = 1) =>
        new(default, Set: new ManaOutputSet.CommanderIdentity(), Rider: new ManaRiderDef.ScryWhenCreatureSharesType(count));

    [Fact]
    public void TheGeneratorWritesTheReadSetAndRider()
    {
        var row = Pool("Path of Ancestry");
        var line = PrintedLines.Of(row).Single(l => Family.Read(row, l.RecordText) is not null);
        var reading = Family.Read(row, line.RecordText)!;
        reading.Parameters.Should().Be("1");
        Family.TryRender(reading).Should().Be(line.RecordText);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);

        Family.Define(reading)!.Value.Should().Equal(Frame());
        var card = Written(row);
        card.Definition.Faces[0].Abilities.Should().Contain(Frame());
        DefinitionSource.Write(card).Should().Contain(
            ".WithAbility(new TapManaDef(default, Set: new ManaOutputSet.CommanderIdentity(), Rider: new ManaRiderDef.ScryWhenCreatureSharesType(1)))")
            .And.NotContain(line.Text);
    }

    [Theory]
    [InlineData("{T}: Add one mana of any color in your commander's color identity.")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a creature spell that shares a creature type with your commander, scry 0.")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a creature spell that shares a creature type with your commander, scry 01.")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a creature spell that shares a creature type with your commander, scry X.")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a creature spell that shares a creature type with your commander, scry 1")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a creature spell that shares a creature type with your commander, scry 1. Draw a card.")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a creature spell that shares a creature type with your commander, surveil 1.")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a creature spell, scry 1.")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a spell that shares a creature type with your commander, scry 1.")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a creature spell that shares a creature type with a creature you control, scry 1.")]
    [InlineData("{T}: Add one mana of any color in your commander's color identity. If that mana is spent to cast a creature spell that shares a creature type with your commander, scry 1.")]
    [InlineData("{1}, {T}: Add one mana of any color in your commander's color identity. When that mana is spent to cast a creature spell that shares a creature type with your commander, scry 1.")]
    [InlineData("{T}: Add one mana of any color. When that mana is spent to cast a creature spell that shares a creature type with your commander, scry 1.")]
    [InlineData("{T}: Add {R}. When that mana is spent to cast a red instant or sorcery spell, copy that spell and you may choose new targets for the copy.")]
    public void NeighboringLinesAreRefused(string line) => Family.Read(Row("Zz Fixture", text: line), line).Should().BeNull();

    [Theory]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("01")]
    [InlineData("1 ")]
    [InlineData("one")]
    [InlineData("count")]
    public void NoncanonicalParametersNeitherPrintNorDefine(string parameters)
    {
        var reading = new LineReading("commander-identity-scry-mana", parameters);
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
    }

    [Fact]
    public void AReadingWithASelfOrARest_IsNoDefinition()
    {
        var reading = new LineReading("commander-identity-scry-mana", "2");
        Family.Define(reading).Should().NotBeNull();
        Family.Define(reading with { Self = WholeLineFamily.OwnName }).Should().BeNull();
        Family.Define(reading with { Rest = "x" }).Should().BeNull();
        Family.Define(reading with { Family = "commander-identity-mana" }).Should().BeNull();
    }

    [Fact]
    public void OnlyTheExactFrameIsWritten()
    {
        var writer = (IAbilitySourceWriter)Family;
        writer.TryWriteAbility(Frame(), "First").Should().NotBeNull().And.Be(writer.TryWriteAbility(Frame(), "Second"));
        writer.TryWriteAbility(Frame(2), "First").Should().NotBeNull().And.NotBe(writer.TryWriteAbility(Frame(), "First"));
        TapManaDef[] mutants =
        [
            Frame() with { Rider = null },
            Frame() with { Outputs = Seq.Of("{G}") },
            Frame() with { Price = new CostDef.Mana("{1}") },
            Frame() with { DamageToController = 1 },
            Frame() with { Set = null },
            Frame() with { Set = new ManaOutputSet.CouldProduce(ReflectedLands.YouControl, ColorsOnly: true) },
        ];
        foreach (var mutant in mutants) writer.TryWriteAbility(mutant, "First").Should().BeNull(mutant.ToString());
    }

    // The plain identity family reads the clause with no rider, and neither writes the other's frame.
    [Fact]
    public void TheFrameWithoutARider_IsTheOtherFamilys()
    {
        var plain = new TapManaDef(default, Set: new ManaOutputSet.CommanderIdentity());
        ((IAbilitySourceWriter)Family).TryWriteAbility(plain, "First").Should().BeNull();
        ((IAbilitySourceWriter)new CommanderIdentityManaFamily()).TryWriteAbility(Frame(), "First").Should().BeNull();
    }
}
