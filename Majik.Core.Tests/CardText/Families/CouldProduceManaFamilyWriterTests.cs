using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class CouldProduceManaFamilyWriterTests
{
    private static readonly CouldProduceManaFamily Family = new();

    [Theory]
    [InlineData("Exotic Orchard", "opponent;colors", ReflectedLands.OpponentControls, true)]
    [InlineData("Fellwar Stone", "opponent;colors", ReflectedLands.OpponentControls, true)]
    [InlineData("Quirion Explorer", "opponent;colors", ReflectedLands.OpponentControls, true)]
    [InlineData("Sylvok Explorer", "opponent;colors", ReflectedLands.OpponentControls, true)]
    [InlineData("Reflecting Pool", "you;types", ReflectedLands.YouControl, false)]
    [InlineData("Naga Vitalist", "you;types", ReflectedLands.YouControl, false)]
    [InlineData("Harvester Druid", "you;colors", ReflectedLands.YouControl, true)]
    [InlineData("Star Compass", "basic;colors", ReflectedLands.BasicYouControl, true)]
    public void TheGeneratorWritesTheReadSet(string name, string parameters, ReflectedLands lands, bool colorsOnly)
    {
        var row = Pool(name);
        var line = PrintedLines.Of(row).Single(l => Family.Read(row, l.RecordText) is not null);
        var reading = Family.Read(row, line.RecordText)!;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line.RecordText);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);

        var definition = new TapManaDef(default, Set: new ManaOutputSet.CouldProduce(lands, colorsOnly));
        Family.Define(reading)!.Value.Should().Equal(definition);
        var card = Written(row);
        card.Definition.Faces[0].Abilities.Should().Contain(definition);
        DefinitionSource.Write(card).Should().Contain(
            $".WithAbility(new TapManaDef(default, Set: new ManaOutputSet.CouldProduce(ReflectedLands.{lands}, "
            + $"ColorsOnly: {(colorsOnly ? "true" : "false")})))").And.NotContain(line.Text);
    }

    [Fact]
    public void AReadBesideAnotherParagraph_LeavesTheCardRefused()
    {
        var row = Pool("Cactus Preserve");
        PrintedLines.Of(row).Where(l => Family.Read(row, l.RecordText) is not null).Should().ContainSingle()
            .Which.Text.Should().Be("{T}: Add one mana of any type that a land you control could produce.");
        Refused(row).Should().ContainSingle().Which.Should().Be("line 3 is not read whole by any family");
    }

    [Theory]
    [InlineData("{T}: Add one mana of any color that a Gate you control could produce.")]
    [InlineData("{T}: Add one mana of any type that a Gate you control could produce.")]
    [InlineData("{T}, Pay 1 life: Add one mana of any type that a land you control could produce.")]
    [InlineData("{1}, {T}: Add one mana of any color that a land an opponent controls could produce.")]
    [InlineData("{T}: Add one mana of any type that a land you control could produce. If this creature has a +1/+1 counter on it, add three mana of that type instead.")]
    [InlineData("{T}: Add two mana of any one color that a land you control could produce.")]
    [InlineData("{T}: Add one mana of any color that a land you control could produce")]
    [InlineData("{T}: Add one mana of any color that lands you control could produce.")]
    [InlineData("{T}, Untap a tapped land an opponent controls: Add one mana of any type that land could produce.")]
    [InlineData("Sacrifice a land: Add one mana of any type the sacrificed land could produce.")]
    [InlineData("{T}: Add one mana of any color among legendary creatures and planeswalkers you control.")]
    [InlineData("{T}: Add one mana of any color.")]
    public void NeighboringLinesAreRefused(string line) => Family.Read(Row("Zz Fixture", text: line), line).Should().BeNull();

    [Theory]
    [InlineData("opponent")]
    [InlineData("opponent;mana")]
    [InlineData("gate;colors")]
    [InlineData("basic ;colors")]
    [InlineData("you;colors;")]
    [InlineData("")]
    public void NoncanonicalParametersNeitherPrintNorDefine(string parameters)
    {
        var reading = new LineReading("could-produce-mana", parameters);
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
    }

    [Fact]
    public void OnlyTheExactFrameIsWritten()
    {
        var writer = (IAbilitySourceWriter)Family;
        var set = new ManaOutputSet.CouldProduce(ReflectedLands.YouControl, ColorsOnly: false);
        var frame = new TapManaDef(default, Set: set);
        writer.TryWriteAbility(frame, "First").Should().NotBeNull().And.Be(writer.TryWriteAbility(frame, "Second"));
        TapManaDef[] mutants =
        [
            frame with { Outputs = Seq.Of("{G}") },
            frame with { Price = new CostDef.Mana("{1}") },
            frame with { DamageToController = 1 },
            frame with { Set = null },
            frame with { Set = new ManaOutputSet.CommanderIdentity() },
            frame with { Set = set with { Lands = ReflectedLands.GateYouControl } },
        ];
        foreach (var mutant in mutants) writer.TryWriteAbility(mutant, "First").Should().BeNull(mutant.ToString());
    }

    // A set is the whole of what the frame makes: it prints no mana of its own and has no price.
    [Fact]
    public void ASetBesidePrintedOutputs_IsNoFrame()
    {
        var card = CardDefinition.Artifact("Zz Fixture Set", "{0}").WithAbility(new TapManaDef(Seq.Of("{G}"),
            Set: new ManaOutputSet.CouldProduce(ReflectedLands.YouControl, ColorsOnly: true))).Build();

        var build = () => DefinitionBuild.Build(card,
            Majik.Core.Game.GameBuilder.BuildTemplate(null, "fixture", new Majik.Core.Game.GameOptions()).Seat);

        build.Should().Throw<InvalidOperationException>();
    }
}
