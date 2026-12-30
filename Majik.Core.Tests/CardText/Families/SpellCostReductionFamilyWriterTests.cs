using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class SpellCostReductionFamilyWriterTests
{
    private static readonly SpellCostReductionFamily Family = new();

    private static CostModifierDef Frame(int amount, CostSpellFilter filter, bool eachSpell = false) =>
        new(ModifierLifetime.Battlefield, AffectedCaster.Controller, CostCondition.Always, CostOperation.Reduce, amount, filter)
        { EachSpell = eachSpell };

    [Theory]
    [InlineData("Dragonspeaker Shaman", "2;Dragon", "new CostSpellFilter.Subtype(CardSubtype.Dragon)")]
    [InlineData("Enthusiastic Mechanaut", "1;artifact", "new CostSpellFilter.Type(CardType.Artifact)")]
    [InlineData("Cloud Key", "1;of the chosen type", "new CostSpellFilter.ChosenType()")]
    [InlineData("Sapphire Medallion", "1;blue", "new CostSpellFilter.Color(ManaColor.Blue)")]
    [InlineData("Goreclaw, Terror of Qal Sisma", "2;creature with power 4 or greater",
        "new CostSpellFilter.CreaturePower(new ObjectFilter.PowerCompared(4, AtLeast: true))")]
    [InlineData("Geist of Saint Thalia", "1;noncreature", "new CostSpellFilter.Except(new CostSpellFilter.Type(CardType.Creature))")]
    [InlineData("Mana Matrix", "2;instant and enchantment",
        "new CostSpellFilter.Either(new CostSpellFilter.Type(CardType.Instant), new CostSpellFilter.Type(CardType.Enchantment), true)")]
    [InlineData("Gagh Slinger", "1;Klingon spells and Warrior",
        "new CostSpellFilter.Either(new CostSpellFilter.Subtype(CardSubtype.Klingon), new CostSpellFilter.Subtype(CardSubtype.Warrior), true)")]
    [InlineData("Thornscape Familiar", "1;red spells and white",
        "new CostSpellFilter.Either(new CostSpellFilter.Color(ManaColor.Red), new CostSpellFilter.Color(ManaColor.White), true)")]
    public void TheGeneratorWritesTheReadFilter(string name, string parameters, string filter)
    {
        var row = Pool(name);
        var line = PrintedLines.Of(row).Single(l => Family.Read(row, l.RecordText) is not null);
        var reading = Family.Read(row, line.RecordText)!;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line.RecordText);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<CostModifierDef>()
            .Which.Should().Match<CostModifierDef>(f => f.Lifetime == ModifierLifetime.Battlefield && f.Caster == AffectedCaster.Controller
                && f.Operation == CostOperation.Reduce && f.Filter != null && f.Pips == default && f.Amount == null);

        DefinitionSource.Write(Written(row)).Should().Contain($"CostOperation.Reduce, {parameters.Split(';')[0]}, {filter})").And.NotContain(line.Text);
    }

    [Fact]
    public void TheWrittenCallNeedsTheNamespacesOfTheFilterAndNoOthers()
    {
        var writer = (IAbilitySourceWriter)Family;

        var type = writer.TryWriteAbility(Frame(1, new CostSpellFilter.Type(CardType.Artifact)), "First")!.Value;
        var color = writer.TryWriteAbility(Frame(1, new CostSpellFilter.Color(ManaColor.Red)), "First")!.Value;
        var both = writer.TryWriteAbility(Frame(1, new CostSpellFilter.Both(
            new CostSpellFilter.Color(ManaColor.Red), new CostSpellFilter.Type(CardType.Creature))), "First")!.Value;

        type.Namespaces.Should().Equal("Majik.Core.Cards.Types");
        color.Namespaces.Should().Equal("Majik.Core.ValueObjects");
        both.Namespaces.Should().Equal("Majik.Core.Cards.Types", "Majik.Core.ValueObjects");
        both.Call.Should().Contain("new CostSpellFilter.Both(new CostSpellFilter.Color(ManaColor.Red), new CostSpellFilter.Type(CardType.Creature))");
    }

    [Fact]
    public void AnEachSpellLineIsWrittenWithItsFlag()
    {
        var reading = Family.Read(Row("Zz Fixture Each", text: "Each spell you cast that's red or green costs {1} less to cast."),
            "Each spell you cast that's red or green costs {1} less to cast.")!;

        reading.Parameters.Should().Be("1;each red or green");
        Family.TryRender(reading).Should().Be("Each spell you cast that's red or green costs {1} less to cast.");
        var frame = (CostModifierDef)Family.Define(reading)!.Value.Single();
        frame.EachSpell.Should().BeTrue();
        var call = ((IAbilitySourceWriter)Family).TryWriteAbility(frame, "Zz")!.Value.Call;
        call.Should().EndWith("{ EachSpell = true })");
        SpellCostReductionFamilyPartitions.Of(reading).Should().Be(SpellCostReductionFamily.EachSpellPartition);
    }

    [Theory]
    [InlineData("This spell costs {1} less to cast.")]
    [InlineData("Spells you cast cost {1} less to cast.")]
    [InlineData("Creature spells cost {1} less to cast.")]
    [InlineData("Creature spells you cast cost {1} more to cast.")]
    [InlineData("Creature spells you cast cost {0} less to cast.")]
    [InlineData("Creature spells you cast cost {R} less to cast.")]
    [InlineData("Creature spells you cast cost {1}{R} less to cast.")]
    [InlineData("Creature spells you cast cost {1} less to cast")]
    [InlineData("Creature spells you cast this turn cost {1} less to cast.")]
    [InlineData("Creature spells you cast with power 4 or less cost {2} less to cast.")]
    [InlineData("Artifact spells you cast with power 4 or greater cost {2} less to cast.")]
    [InlineData("Creature spells you cast with power 04 or greater cost {2} less to cast.")]
    [InlineData("Creature spells you cast with power 4 or greater cost {R} less to cast.")]
    [InlineData("Creature spells you cast cost {1} less to cast. Draw a card.")]
    [InlineData("Spells you cast of the chosen type cost {1} less to cast.")]
    [InlineData("Legendary spells you cast cost {1} less to cast.")]
    [InlineData("Kithkin spells or Soldier spells you cast cost {1} less to cast.")]
    [InlineData("Red spells and Soldier spells you cast cost {1} less to cast.")]
    [InlineData("Colorless spells and red spells you cast cost {1} less to cast.")]
    [InlineData("Kithkin spells and creature spells you cast cost {1} less to cast.")]
    [InlineData("Elf Warrior spells and Soldier spells you cast cost {1} less to cast.")]
    [InlineData("Elf spells and Goblin spells and Soldier spells you cast cost {1} less to cast.")]
    [InlineData("Angel spells and Human spells you cast cost {1} less to cast for each +1/+1 counter on this creature.")]
    [InlineData("Creature spells and artifact spells you cast with power 4 or greater cost {2} less to cast.")]
    [InlineData("Face-down creature spells you cast cost {1} less to cast.")]
    [InlineData("Each spell that's red or green costs {1} less to cast.")]
    [InlineData("Each spell you cast that's a creature costs {1} less to cast.")]
    [InlineData("The first spell you cast each turn costs {1} less to cast.")]
    public void NeighboringLinesAreRefused(string line) => Family.Read(Row("Zz Fixture", text: line), line).Should().BeNull();

    // The frame does not carry the repeated noun, so only the whole-line reading can print such a line back.
    [Theory]
    [InlineData("Klingon spells and Warrior spells you cast cost {1} less to cast.")]
    [InlineData("Red spells and white spells you cast cost {1} less to cast.")]
    public void TheNodeReaderClaimsNoLineItCannotPrintBack(string line)
    {
        var node = new CostModifierFamily();
        var read = node.Read(new Phrase(line), null!);
        (read is null ? line : node.Render(read, null!)).Should().Be(line);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1;")]
    [InlineData(";Dragon")]
    [InlineData("0;Dragon")]
    [InlineData("01;Dragon")]
    [InlineData("-1;Dragon")]
    [InlineData("1;dragon")]
    [InlineData("1;Dragon;x")]
    [InlineData("1;each Dragon")]
    [InlineData("1;each red spells and white")]
    [InlineData("1;Red spells and white")]
    [InlineData("1;Klingon spells and red")]
    [InlineData("1;each")]
    [InlineData("1;Creature")]
    [InlineData("1;red creature spells")]
    [InlineData("1;creature and instant or sorcery")]
    [InlineData("2;each creature with power 4 or greater")]
    [InlineData("2;creature with power 4 or less")]
    public void NoncanonicalParametersNeitherPrintNorDefine(string parameters)
    {
        var reading = new LineReading("spell-cost-reduction", parameters);
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
    }

    [Fact]
    public void OnlyTheExactFrameIsWritten()
    {
        var writer = (IAbilitySourceWriter)Family;
        var filter = new CostSpellFilter.Subtype(CardSubtype.Dragon);
        var frame = Frame(1, filter);
        writer.TryWriteAbility(frame, "First")!.Value.Call.Should().Be(writer.TryWriteAbility(frame, "Second")!.Value.Call);
        CostModifierDef[] mutants =
        [
            frame with { Generic = 0 },
            frame with { Pips = new CostPips(Red: 1) },
            frame with { Amount = new CostZoneAmount(CostZoneScope.Own, CostZoneMeasure.Count) },
            frame with { Lifetime = ModifierLifetime.ThisSpell },
            frame with { Caster = AffectedCaster.Any },
            frame with { Condition = CostCondition.OutsideCastersTurn },
            frame with { Operation = CostOperation.Increase },
            frame with { Filter = null },
            frame with { Filter = new CostSpellFilter.Any() },
            Frame(0, new CostSpellFilter.ChosenType()),
            Frame(1, new CostSpellFilter.ChosenType(), eachSpell: true),
            frame with { Filter = new CostSpellFilter.Supertype(CardSupertype.Legendary) },
            frame with { SourceParagraph = new FaceParagraph(1, "Dragon spells you cast cost {1} less to cast.") },
            frame with { PrintedKeyword = CostKeyword.Affinity },
            // "Each spell you cast that's" names colours only.
            frame with { EachSpell = true },
        ];
        foreach (var mutant in mutants) writer.TryWriteAbility(mutant, "First").Should().BeNull(mutant.ToString());

        // A pair of any two atoms is a list the line prints.
        writer.TryWriteAbility(frame with { Filter = new CostSpellFilter.Either(filter, new CostSpellFilter.Type(CardType.Creature), false) }, "First")
            .Should().NotBeNull();
    }
}

internal static class SpellCostReductionFamilyPartitions
{
    internal static string Of(LineReading reading) => SpellCostReductionFamily.PartitionOf(reading);
}
