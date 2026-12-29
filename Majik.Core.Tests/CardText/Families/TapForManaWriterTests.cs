using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#5894, #6076 — the definition form and the writer of "{T}: Add [mana]." (CR 605.1a, 106.1).</summary>
[Trait("NotAGuard", "unit tests of one family's writer, the command over a folder of its own")]
public sealed class TapForManaWriterTests
{
    private static readonly WholeLineFamily Family = new TapForManaFamily();
    private const string DragonMana = "{T}: Add one mana of any color. Spend this mana only to cast a Dragon creature spell.";

    private static GeneratedCard Card(string line) =>
        Written(Row("Zz Fixture Stone", "Artifact", line, cost: "{2}", power: null, toughness: null));

    [Theory]
    [InlineData("{T}: Add {G}.", "{G}")]
    [InlineData("{T}: Add {C}.", "{C}")]
    [InlineData("{T}: Add {G}{G}{G}.", "{G}{G}{G}")]
    [InlineData("{T}: Add {C}{G}.", "{C}{G}")]
    [InlineData("{T}: Add {B} or {R}.", "{B}|{R}")]
    [InlineData("{T}: Add {G} or {W}.", "{G}|{W}")]
    [InlineData("{T}: Add {B}, {G}, or {U}.", "{B}|{G}|{U}")]
    [InlineData("{T}: Add one mana of any color.", "{W}|{U}|{B}|{R}|{G}")]
    [InlineData("{T}: Add {R}, {G}, {W}, or {U}.", "{R}|{G}|{W}|{U}")]
    [InlineData("{T}: Add {W}, {U}, {B}, {G}, or {R}.", "{W}|{U}|{B}|{G}|{R}")]
    [InlineData("{T}: Add {C}, {W}, {U}, {B}, or {R}.", "{C}|{W}|{U}|{B}|{R}")]
    [InlineData("{T}: Add two mana of any one color.", "{W}{W}|{U}{U}|{B}{B}|{R}{R}|{G}{G}")]
    [InlineData("{T}: Add three mana of any one color.", "{W}{W}{W}|{U}{U}{U}|{B}{B}{B}|{R}{R}{R}|{G}{G}{G}")]
    [InlineData("{T}: Add nine mana of any one color.", "{W}{W}{W}{W}{W}{W}{W}{W}{W}|{U}{U}{U}{U}{U}{U}{U}{U}{U}|{B}{B}{B}{B}{B}{B}{B}{B}{B}|{R}{R}{R}{R}{R}{R}{R}{R}{R}|{G}{G}{G}{G}{G}{G}{G}{G}{G}")]
    public void TheLine_IsOneRecordOfItsOutputsInPrintedOrder_AndIsWrittenBack(string line, string outputs)
    {
        var card = Card(line);

        var expected = outputs.Split('|');
        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().BeOfType<TapManaDef>()
            .Which.Outputs.Should().Equal(expected);
        DefinitionSource.Write(card).Should().Contain(
                $"WithAbility(new TapManaDef(Seq.Of({string.Join(", ", expected.Select(o => $"\"{o}\""))})))")
            .And.NotContain("Add ");
    }

    [Theory]
    [InlineData("B or B")]
    [InlineData("")]
    [InlineData("X")]
    [InlineData("G\n")]
    [InlineData("G or U\n")]
    [InlineData("1 of any one color")]
    [InlineData("0 of any one color")]
    [InlineData("10 of any one color")]
    [InlineData("X of any one color")]
    [InlineData("3 of any one color\n")]
    [InlineData("W or U or B or R or G")]
    [InlineData("W or U or B or R or G or C")]
    [InlineData("W or U or B or W")]
    public void ParametersTheFamilyDoesNotRead_HaveNoDefinitionForm(string parameters) =>
        Family.Define(new LineReading("tap-for-mana", parameters)).Should().BeNull();

    [Fact]
    public void AReadingWithOtherWords_IsNeverReducedToItsOutput()
    {
        Family.Define(new LineReading("another-family", "G")).Should().BeNull();
        Family.Define(new LineReading("tap-for-mana", "G", Self: "land")).Should().BeNull();
        Family.Define(new LineReading("tap-for-mana", "any color", Rest: "Activate only once each turn.")).Should().BeNull();
    }

    [Theory]
    [InlineData("{1}, {T}: Add one mana of any color.")]
    [InlineData("{T}: Add {G} or {W}. This land deals 1 damage to you.")]
    [InlineData("{T}: Add one mana of any color. Spend this mana only to cast noncreature spells.")]
    [InlineData("{T}: Add one mana of any color. Spend this mana only to cast creature spells with no abilities.")]
    [InlineData("{T}: Add {G}. Activate only if you control a Forest.")]
    [InlineData("{T}: Add one mana of any type.")]
    [InlineData("{T}: Add one mana of any one color.")]
    [InlineData("{T}: Add X mana of any one color, where X is this creature's power.")]
    [InlineData("{T}: Add X mana of any one color.")]
    [InlineData("{T}: Add ten mana of any one color.")]
    [InlineData("{T}: Add two mana of any color.")]
    [InlineData("{T}: Add three mana in any combination of colors.")]
    [InlineData("{T}: Add two mana of any one color. Spend this mana only to cast spells from your graveyard.")]
    [InlineData("{T}: Add three mana of any one color. Activate only if you control three or more lands with the same name.")]
    [InlineData("{T}: Add three mana of any one color. Sacrifice this artifact.")]
    [InlineData("{1}, {T}: Add three mana of any one color.")]
    [InlineData("Exhaust — {T}: Add three mana of any one color.")]
    [InlineData("Lands you control have \"{T}: Add three mana of any one color.\"")]
    [InlineData("{T}: Add three mana of any one color")]
    [InlineData("{T}: add three mana of any one color.")]
    [InlineData("{T}: Add {W}, {U}, {B}, {R}, or {G}.")]
    [InlineData("{T}: Add {W}, {U}, {B}, {R}, {G}, or {C}.")]
    [InlineData("{T}: Add {W}, {U}, or {W}.")]
    [InlineData("{T}: Add {W}, {U}, {B}, or {W}.")]
    [InlineData("{T}: Add {W}, {U}, {B}, {R}.")]
    [InlineData("{T}: Add {W}, {U}, {B}, and {R}.")]
    [InlineData("{T}: Add {W}, {U}, or {B}, or {R}.")]
    [InlineData("{T}: Add {C}.\n{T}: Add {G}.")]
    public void AnotherCostRiderOrAbility_IsNeverPartOfThePlainLine(string text) =>
        Family.Read((CardEntity?)null, text).Should().BeNull();

    [Fact]
    public void TwoPrintedAbilities_StaySeparateAndOrdered()
    {
        var card = Card("{T}: Add {C}.\n{T}: Add {G} or {W}.");

        card.Definition.Faces[0].Abilities.Should().Equal(
            new TapManaDef(Seq.Of("{C}")), new TapManaDef(Seq.Of("{G}", "{W}")));
        DefinitionSource.Write(card).Should().Contain(
            "WithAbility(new TapManaDef(Seq.Of(\"{C}\")))\n        .WithAbility(new TapManaDef(Seq.Of(\"{G}\", \"{W}\")))");
    }

    [Theory]
    [InlineData("a Dragon", CardSubtype.Dragon)]
    [InlineData("an Elf", CardSubtype.Elf)]
    public void RestrictedColors_WriteBothTheSubtypeAndTheCreatureType(string noun, CardSubtype subtype)
    {
        var text = $"{{T}}: Add one mana of any color. Spend this mana only to cast {noun} creature spell.";
        var card = Card("{T}: Add {C}.\n" + text);
        var frames = card.Definition.Faces[0].Abilities;
        frames.Should().Equal(new TapManaDef(Seq.Of("{C}")),
            new TapManaDef(Seq.Of("{W}", "{U}", "{B}", "{R}", "{G}"),
                SpendOnly: new SpendOnlyDef(new CostSpellFilter.Both(new CostSpellFilter.Subtype(subtype), new CostSpellFilter.Type(CardType.Creature)))));
        DefinitionSource.Write(card).Should().Contain(
            $"SpendOnly: new SpendOnlyDef(new CostSpellFilter.Both(new CostSpellFilter.Subtype(CardSubtype.{subtype}), new CostSpellFilter.Type(CardType.Creature))))");
        var reading = Family.Read((CardEntity?)null, text)!;
        Family.TryRender(reading).Should().Be(text);
        Family.Uncite(Family.Cite(reading)).Should().Be(reading);
    }

    [Theory]
    [InlineData("an Dragon creature spell.")]
    [InlineData("a Forest creature spell.")]
    [InlineData("a Dragon or a Goblin creature spell.")]
    [InlineData("a creature spell of the chosen type.")]
    [InlineData("a Dragon creature spell. Activate only once each turn.")]
    public void OtherSpendingScopesHaveNoReading(string ending) => Family.Read((CardEntity?)null,
        "{T}: Add one mana of any color. Spend this mana only to cast " + ending).Should().BeNull();

    [Fact]
    public void TheRestrictedLineCannotBeDetachedFromAStationParagraph()
    {
        var card = Row("Zz Fixture Station", "Artifact — Spacecraft", "Station\n4+ | " + DragonMana,
            cost: "{2}", power: null, toughness: null);
        Family.Read(card, DragonMana).Should().BeNull();
        Family.Read(card, "4+ | " + DragonMana).Should().BeNull();
    }

    [Theory]
    [InlineData("Other lands you control have “{0}”\n{0}", 2, 1)]
    [InlineData("{0}\nOther lands you control have “{0}”", 1, 2)]
    [InlineData("{0}\nStation\n4+ | {0}", 1, 3)]
    public void OnlyTheOwnedRestrictedManaOccurrenceReadsBesideAnIdenticalScopedAbility(
        string oracleFormat, int ownedNumber, int scopedNumber)
    {
        const string citation = "family:tap-for-mana(any color;Dragon)";
        var card = Row("Zz Mana Scope Fixture", "Land", string.Format(oracleFormat, DragonMana),
            cost: null, power: null, toughness: null);
        var lines = PrintedLines.Of(card);
        var owned = lines[ownedNumber];
        var scoped = lines[scopedNumber];
        var expected = new LineReading(Family.Name, "any color;Dragon");

        Family.Read(card, DragonMana).Should().BeNull();
        Grammar.Engine.ReadLine<LineReading>(DragonMana, card, out _).Should().BeNull();
        Family.Uncite(citation, card).Should().BeNull();
        Family.Read(card, scoped).Should().BeNull();
        Grammar.Engine.ReadLine<LineReading>(scoped, card, out _).Should().BeNull();
        Family.Uncite(citation, card, scoped).Should().BeNull();
        Family.Read(card, owned).Should().Be(expected);
        Grammar.Engine.ReadLine<LineReading>(owned, card, out _).Should().Be(expected);
        Family.Uncite(citation, card, owned).Should().Be(expected);
        Family.Define(expected)!.Value.Should().Equal(new TapManaDef(Seq.Of("{W}", "{U}", "{B}", "{R}", "{G}"),
            SpendOnly: new SpendOnlyDef(CostSpellFilter.CreatureOfSubtype(CardSubtype.Dragon))));
    }

    // The writer takes exactly what the family defines: any other list of outputs is another shape.
    [Theory]
    [InlineData()]
    [InlineData("{G}", "{G}")]
    [InlineData("{C}{C}", "{R}")]
    [InlineData("{W}{W}", "{U}{U}", "{B}{B}", "{R}{R}", "{G}{G}{G}")]
    [InlineData("{U}{U}", "{W}{W}", "{B}{B}", "{R}{R}", "{G}{G}")]
    [InlineData("{W}{W}", "{U}{U}", "{B}{B}", "{R}{R}")]
    [InlineData("{W}", "{U}", "{B}", "{R}", "{G}", "{C}")]
    [InlineData("{W}{W}{W}{W}{W}{W}{W}{W}{W}{W}", "{U}{U}{U}{U}{U}{U}{U}{U}{U}{U}", "{B}{B}{B}{B}{B}{B}{B}{B}{B}{B}",
        "{R}{R}{R}{R}{R}{R}{R}{R}{R}{R}", "{G}{G}{G}{G}{G}{G}{G}{G}{G}{G}")]
    [InlineData("{W}{W}", "{U}", "{B}{B}", "{R}", "{G}{G}")]
    [InlineData("{G}", "{R}", "{G}")]
    [InlineData("G")]
    [InlineData("{2}")]
    [InlineData("{X}")]
    public void ARecordTheFamilyDoesNotDefine_HasNoWriter(params string[] outputs)
    {
        var write = () => DefinitionSource.Write(Hand(new TapManaDef(new Seq<string>(outputs))));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
    }

    // One record for a printed mana ability: the reader of printed transform faces makes the family's (#5894).
    [Fact]
    public void ThePrintedTransformReader_MakesTheFamilysRecord()
    {
        var checkedLines = 0;
        foreach (var row in EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
                     .Where(r => r.Layout == "transform"))
        {
            if (row.Print is not { } print || !PrintedTransformCreatureFaces.CanBuild(print)) continue;
            foreach (var frame in PrintedTransformCreatureFaces.Read(print).Faces.SelectMany(f => f.Abilities).OfType<TapManaDef>())
            {
                var paragraph = frame.SourceParagraph!.Value.Text;
                if (Family.Read((CardEntity?)null, paragraph) is not { } reading) continue;
                Family.Define(reading)!.Value.Should().Equal([frame with { SourceParagraph = null }], $"{row.Name}: {paragraph}");
                checkedLines++;
            }
        }

        checkedLines.Should().BePositive("a pool transform creature prints a tap-mana line");
    }

    [Theory]
    [InlineData("Ancient Den", "WithAbility(new TapManaDef(Seq.Of(\"{W}\")))")]
    [InlineData("Gumato", "WithKeyword(\"Vigilance\")\n        .WithAbility(new TapManaDef(Seq.Of(\"{G}{G}{G}\")))")]
    [InlineData("Lotus Guardian", "WithKeyword(\"Flying\")\n        .WithAbility(new TapManaDef(Seq.Of(\"{W}\", \"{U}\", \"{B}\", \"{R}\", \"{G}\")))")]
    [InlineData("Nantuko Elder", "WithAbility(new TapManaDef(Seq.Of(\"{C}{G}\")))")]
    [InlineData("Gilded Lotus", "WithAbility(new TapManaDef(Seq.Of(\"{W}{W}{W}\", \"{U}{U}{U}\", \"{B}{B}{B}\", \"{R}{R}{R}\", \"{G}{G}{G}\")))")]
    [InlineData("Transdimensional Bovine", "WithKeyword(\"Flying\")\n        .WithAbility(new TapManaDef(Seq.Of(\"{W}{W}\", \"{U}{U}\", \"{B}{B}\", \"{R}{R}\", \"{G}{G}\")))")]
    [InlineData("Urborg Elf", "WithAbility(new TapManaDef(Seq.Of(\"{B}\", \"{G}\", \"{U}\")))")]
    public void ACommandRun_WritesThePoolCardsInPrintedOrder(string name, string calls)
    {
        using var folder = new GeneratedFolder();

        var run = folder.RunData("--card", name);

        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("1 written");
        folder.ReadDefinition(name).Should().Be(Written(Pool(name)).Definition);
        FileOf(Pool(name)).Should().Contain(calls);
    }
}
