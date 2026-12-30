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

    private static string Call(string outputs, string price = "{1}", bool tap = true, bool once = false) =>
        $"WithAbility(new TapManaDef(Seq.Of({string.Join(", ", outputs.Split('|').Select(o => $"\"{o}\""))}), new CostDef.Mana(\"{price}\")"
        + (tap ? "" : ", Tap: false") + (once ? ", OnceEachTurn: true" : "") + "))";

    [Theory]
    [InlineData("{1}, {T}: Add {U}{B}.", "{U}{B}")]
    [InlineData("{1}, {T}: Add {U}.", "{U}")]
    [InlineData("{1}, {T}: Add {G}{G}{G}.", "{G}{G}{G}")]
    [InlineData("{1}, {T}: Add one mana of any color.", "{W}|{U}|{B}|{R}|{G}")]
    [InlineData("{2}, {T}: Add one mana of any color.", "{W}|{U}|{B}|{R}|{G}", "{2}")]
    [InlineData("{G}, {T}: Add one mana of any color.", "{W}|{U}|{B}|{R}|{G}", "{G}")]
    [InlineData("{1}, {T}: Add {B} or {R}.", "{B}|{R}")]
    [InlineData("{1}, {T}: Add {W}, {U}, {B}, or {R}.", "{W}|{U}|{B}|{R}")]
    [InlineData("{1}, {T}: Add {U}{B}{R}{G}.", "{U}{B}{R}{G}")]
    [InlineData("{1}: Add one mana of any color.", "{W}|{U}|{B}|{R}|{G}", "{1}", false)]
    [InlineData("{1}, {T}: Add {U}{B}. Activate only once each turn.", "{U}{B}", "{1}", true, true)]
    public void TheLine_IsOneRecordOfItsOutputsAndItsPrice_AndIsWrittenBack(string line, string outputs,
        string price = "{1}", bool tap = true, bool once = false)
    {
        var card = Card(line);

        card.Definition.Faces[0].Abilities.Should().Equal(
            new TapManaDef(new Seq<string>(outputs.Split('|')), new CostDef.Mana(price), Tap: tap, OnceEachTurn: once));
        DefinitionSource.Write(card).Should().Contain(Call(outputs, price, tap, once)).And.NotContain("Add ");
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

    // CR 106.6, 107.14, 119.4, 608.2h: a price in life or energy, a limit on the mana, and a count of the board.
    [Theory]
    [InlineData("{T}, Pay 1 life: Add one mana of any color.", "MaterialCost: new CostDef.Life(1)")]
    [InlineData("{T}, Pay {E}{E}: Add {G}.", "MaterialCost: new CostDef.Energy(2)")]
    [InlineData("{T}: Add {C}{C}{C}. Spend this mana only to cast artifact spells.", "SpendOnly: new SpendOnlyDef(")]
    [InlineData("{T}: Add one mana of any color. Spend this mana only to cast a legendary spell, and that spell can't be countered.",
        "Rider: new ManaRiderDef.SpellCantBeCountered()")]
    [InlineData("{T}: Add {G} for each Elf on the battlefield.", "Counted: ")]
    [InlineData("{2}, {T}: Add {B} for each Swamp you control.", "Counted: ")]
    public void APricedLimitedOrCountedLine_IsWrittenBack(string line, string written)
    {
        var card = Card(line);

        Family.Define(Family.Read((CardEntity?)null, line)!)!.Value.Should().Equal(card.Definition.Faces[0].Abilities);
        DefinitionSource.Write(card).Should().Contain(written).And.NotContain("Add {");
    }

    // The nearest wordings the families leave unread; the first two belong to tap-for-mana.
    [Theory]
    [InlineData("{T}: Add {G}.")]
    [InlineData("{T}: Add one mana of any color. Spend this mana only to cast a Goblin creature spell.")]
    [InlineData("{T}, Pay X life: Add {G}.")]
    [InlineData("{T}, Pay {E}: Add {C}. Draw a card.")]
    [InlineData("{T}: Add {C}. Spend this mana only to cast noncreature spells.")]
    [InlineData("{T}: Add {C}. Spend this mana only to activate abilities.")]
    [InlineData("{T}: Add {C}. Spend this mana only to cast spells from your graveyard.")]
    [InlineData("{T}: Add {G} for each creature card in your graveyard.")]
    [InlineData("{T}: Add {G} for each creature you control. Spend this mana only to cast creature spells.")]
    public void TheNearestOtherWording_IsNotThisFamilys(string text) =>
        Family.Read((CardEntity?)null, text).Should().BeNull();

    // Extra instructions and unsupported prices stay outside the fixed mana frame.
    [Theory]
    [InlineData("{X}, {T}: Add one mana of any color.")]
    [InlineData("{1}{1}, {T}: Add one mana of any color.")]
    [InlineData("{1}, {T}: Add {B} or {B}.")]
    [InlineData("{1}, {T}: Add {U}{B}. Activate only as a sorcery.")]
    [InlineData("{1}, {T}, Sacrifice this artifact: Add one mana of any color.")]
    [InlineData("{1}: Add one mana of any color. Draw a card.")]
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
    [InlineData("{2/U}")]
    [InlineData("{S}")]
    [InlineData("{X}")]
    [InlineData("{0}")]
    [InlineData("{1}{1}")]
    public void AnotherPrice_HasNoWriter(string price)
    {
        var write = () => DefinitionSource.Write(Hand(new TapManaDef(Seq.Of("{U}{B}"), new CostDef.Mana(price))));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
    }

    [Theory]
    [InlineData("{B}", "{B}")]
    [InlineData("{W}", "{U}", "{B}", "{R}", "{G}", "{C}")]
    [InlineData("{U}{B}", "{R}{G}")]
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
