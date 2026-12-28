using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6420 — the definition form and the writer of "{1}, {T}: Add [mana]." (CR 605.1a, 602.1, 106.1).</summary>
[Trait("NotAGuard", "unit tests of one family's writer, the command over a folder of its own")]
public sealed class PayAndTapForManaWriterTests
{
    private static readonly WholeLineFamily Family = new PayAndTapForManaFamily();

    private static readonly WholeLineFamily Plain = new TapForManaFamily();

    private static GeneratedCard Card(string text) =>
        Written(Row("Zz Fixture Prism", "Artifact", text, cost: "{2}", power: null, toughness: null));

    private static string Call(string outputs) =>
        $"WithAbility(new TapManaDef(Seq.Of({string.Join(", ", outputs.Split('|').Select(o => $"\"{o}\""))}), new CostDef.Mana(\"{{1}}\")))";

    [Theory]
    [InlineData("{1}, {T}: Add {U}{B}.", "{U}{B}")]
    [InlineData("{1}, {T}: Add {U}.", "{U}")]
    [InlineData("{1}, {T}: Add {G}{G}{G}.", "{G}{G}{G}")]
    [InlineData("{1}, {T}: Add one mana of any color.", "{W}|{U}|{B}|{R}|{G}")]
    public void TheLine_IsOneRecordOfItsOutputsAndItsPrice_AndIsWrittenBack(string line, string outputs)
    {
        var card = Card(line);

        card.Definition.Faces[0].Abilities.Should().Equal(
            new TapManaDef(new Seq<string>(outputs.Split('|')), new CostDef.Mana("{1}")));
        DefinitionSource.Write(card).Should().Contain(Call(outputs)).And.NotContain("Add ");
    }

    [Theory]
    [InlineData("1;")]
    [InlineData("1;X")]
    [InlineData("1;UB\n")]
    [InlineData("1;B or R")]
    [InlineData("2;UB")]
    [InlineData("UB")]
    public void ParametersTheFamilyDoesNotRead_HaveNoDefinitionForm(string parameters) =>
        Family.Define(new LineReading("pay-and-tap-for-mana", parameters)).Should().BeNull();

    [Fact]
    public void AReadingWithOtherWords_IsNeverReducedToItsOutput()
    {
        Family.Define(new LineReading("tap-for-mana", "1;UB")).Should().BeNull();
        Family.Define(new LineReading("pay-and-tap-for-mana", "1;UB", Self: "land")).Should().BeNull();
        Family.Define(new LineReading("pay-and-tap-for-mana", "1;UB", Rest: "Activate only once each turn.")).Should().BeNull();
    }

    // Another price, choice, rider or cost is another line: the family reads none of them, so no card gets this frame.
    [Theory]
    [InlineData("{2}, {T}: Add one mana of any color.")]
    [InlineData("{G}, {T}: Add one mana of any color.")]
    [InlineData("{1}, {T}: Add {B} or {R}.")]
    [InlineData("{1}, {T}: Add {U}{B}. Activate only once each turn.")]
    [InlineData("{1}, {T}, Sacrifice this artifact: Add one mana of any color.")]
    [InlineData("{1}: Add one mana of any color.")]
    [InlineData("{T}: Add {C}.")]
    public void AnotherShape_IsNotTheFamilys(string text) =>
        Family.Read((CardEntity?)null, text).Should().BeNull();

    // The price is part of the record: neither writer takes the other's, so no surcharge is dropped or added.
    [Fact]
    public void ThePlainAndThePaidRecords_AreWrittenByTheirOwnFamiliesOnly()
    {
        var card = Card("{T}: Add {C}.\n{1}, {T}: Add one mana of any color.");

        card.Definition.Faces[0].Abilities.Should().Equal(
            new TapManaDef(Seq.Of("{C}")),
            new TapManaDef(Seq.Of("{W}", "{U}", "{B}", "{R}", "{G}"), new CostDef.Mana("{1}")));
        DefinitionSource.Write(card).Should().Contain(
            "WithAbility(new TapManaDef(Seq.Of(\"{C}\")))\n        ." + Call("{W}|{U}|{B}|{R}|{G}"));

        Plain.Define(new LineReading("tap-for-mana", "UB"))!.Value.Single().Should()
            .NotBe(Family.Define(new LineReading("pay-and-tap-for-mana", "1;UB"))!.Value.Single());
    }

    [Theory]
    [InlineData("{2}")]
    [InlineData("{G}")]
    [InlineData("{X}")]
    [InlineData("{0}")]
    [InlineData("{1}{1}")]
    public void AnotherPrice_HasNoWriter(string price)
    {
        var write = () => DefinitionSource.Write(Hand(new TapManaDef(Seq.Of("{U}{B}"), new CostDef.Mana(price))));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
    }

    [Theory]
    [InlineData("{B}", "{R}")]
    [InlineData("{W}", "{U}", "{B}", "{R}")]
    [InlineData("{U}{B}{R}{G}")]
    [InlineData("{2}")]
    public void AnotherListOfOutputsAtThisPrice_HasNoWriter(params string[] outputs)
    {
        var write = () => DefinitionSource.Write(Hand(new TapManaDef(new Seq<string>(outputs), new CostDef.Mana("{1}"))));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
    }

    [Theory]
    [InlineData("Darkwater Catacombs", "{U}{B}")]
    [InlineData("Helionaut", "{W}|{U}|{B}|{R}|{G}")]
    public void ACommandRun_WritesThePoolCards(string name, string outputs)
    {
        using var folder = new GeneratedFolder();

        var run = folder.RunData("--card", name);

        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("1 written");
        folder.ReadDefinition(name).Should().Be(Written(Pool(name)).Definition);
        FileOf(Pool(name)).Should().Contain(Call(outputs));
    }
}
