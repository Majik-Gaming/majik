using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of a whole-line reader and its definition output")]
public sealed class CrewWriterTests
{
    private static readonly CrewFamily Family = new();

    private static CardEntity Vehicle(string text, string type = "Artifact — Vehicle", string name = "Test Vehicle") =>
        new() { Name = name, TypeLine = type, OracleText = text, Power = "3", Toughness = "3", Layout = "normal" };

    private static ActivatedAbilityDef Frame(int power) => new(
        Seq.Of<CostDef>(new CostDef.TapTotalPower(power, crews: true)), default, new EffectDef.BecomeCrewed(), TimingDef.AnyTime);

    [Theory]
    [InlineData("Sleek Schooner", 1)]
    [InlineData("Consulate Dreadnought", 6)]
    public void AVanillaVehicle_RoundTripsAsItsDefinition(string name, int power)
    {
        var generated = Written(Pool(name));
        var reading = generated.Lines.Should().ContainSingle().Subject.Reading;

        reading.Should().Be(new LineReading("crew", power.ToString()));
        Family.Cite(reading).Should().Be($"family:crew({power})");
        Family.Uncite(Family.Cite(reading), Pool(name)).Should().Be(reading);
        Family.TryRender(reading).Should().Be($"Crew {power}");
        generated.Definition.Faces[0].Abilities.Should().Equal(Frame(power));
        DefinitionSource.Write(generated).Should().Contain($".WithCrew({power});");
    }

    [Fact]
    public void TheDefinitionBuildsOneCrewAbilityAndItsKeywordMarker()
    {
        var generated = Written(Pool("Sleek Schooner"));
        using var game = new TestGame();

        var card = (Permanent)DefinitionBuild.Build(generated.Definition, game.Alice);

        var crew = card.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Subject;
        crew.Label.Should().Be("Crew 1");
        crew.Definition.Should().Be(Frame(1));
        crew.Costs.Should().ContainSingle().Which.Should().BeOfType<TapCreaturesWithTotalPowerCost>()
            .Which.Requirement.TotalPower.Should().Be(1);
        crew.Effects.Should().ContainSingle().Which.Description.Should().Be("Crew 1: becomes an artifact creature until end of turn");
        card.Abilities.OfType<KeywordAbility>().Should().ContainSingle(k => k.Keyword == "Crew").Which.Arg.Should().Be(1);
    }

    [Theory]
    [InlineData("Crew 0")]
    [InlineData("Crew 01")]
    [InlineData("Crew -1")]
    [InlineData("Crew X")]
    [InlineData("Crew 1.")]
    [InlineData("Crew 1. Activate only once each turn.")]
    [InlineData("Saddle 1")]
    [InlineData("\"Crew 1\"")]
    [InlineData("Vehicles you control have crew 1.")]
    [InlineData("Flying, crew 1")]
    public void RefusesTextThatIsNotWhollyTheCrewLine(string text) =>
        Family.Read(Vehicle(text), text).Should().BeNull();

    [Theory]
    [InlineData("Artifact — Equipment")]
    [InlineData("Creature — Vehicle Construct // Artifact — Vehicle")]
    [InlineData("Artifact")]
    public void RefusesACardThatIsNotASingleFacedVehicle(string type) =>
        Family.Read(Vehicle("Crew 2", type), "Crew 2").Should().BeNull();

    [Fact]
    public void ReadsTheLineWithItsReminderText()
    {
        const string printed = "Crew 2 (Tap any number of creatures you control with total power 2 or more: "
            + "This Vehicle becomes an artifact creature until end of turn.)";
        Family.Read(Vehicle(printed), "Crew 2").Should().Be(new LineReading("crew", "2"));
    }

    [Fact]
    public void RefusesTheLineInASection()
    {
        var card = Vehicle("Level up {1}\nLEVEL 2-3\n2/2\nCrew 2", "Artifact — Vehicle");
        var line = PrintedLines.Of(card).Single(line => line.Text == "Crew 2");
        line.Section.Kind.Should().NotBe(SectionKind.None);

        Family.Read(card, line.RecordText).Should().BeNull();
    }

    [Fact]
    public void ReadsOnlyTheSingleFacedVehiclesOfThePool()
    {
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        var read = pool.SelectMany(card => PrintedLines.Of(card).Skip(1)
                .Where(line => Family.Read(card, line.RecordText) is not null)
                .Select(_ => card))
            .ToList();

        read.Should().HaveCountGreaterThan(150);
        read.Should().OnlyContain(card => card.TypeLine.Contains("Vehicle", StringComparison.Ordinal) && card.Faces.Count == 0);
        read.Select(card => card.Name).Should().NotContain("Luxurious Locomotive", "its line carries a once-each-turn rider");
    }

    // The writer takes the exact frame and nothing near it: another number, another cost, another effect or timing.
    public static TheoryData<AbilityDef> NearMisses()
    {
        var crew = new CostDef.TapTotalPower(2, crews: true);
        var saddle = new CostDef.TapTotalPower(2, crews: false);
        var effect = new EffectDef.BecomeCrewed();
        return new()
        {
            new ActivatedAbilityDef(Seq.Of<CostDef>(saddle), default, effect, TimingDef.AnyTime),
            new ActivatedAbilityDef(Seq.Of<CostDef>(crew), default, effect, TimingDef.Sorcery),
            new ActivatedAbilityDef(Seq.Of<CostDef>(crew, new CostDef.TapSelf()), default, effect, TimingDef.AnyTime),
            new ActivatedAbilityDef(default, default, effect, TimingDef.AnyTime),
            new ActivatedAbilityDef(Seq.Of<CostDef>(crew), default, effect, TimingDef.AnyTime, "Leap"),
        };
    }

    [Theory]
    [MemberData(nameof(NearMisses))]
    public void TheWriterTakesOnlyTheExactFrame(AbilityDef ability)
    {
        var writer = (IAbilitySourceWriter)Family;

        writer.TryWriteAbility(ability, "Test Vehicle").Should().BeNull();
        writer.TryPrintAbility(ability).Should().BeNull();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void TheWriterWritesAndPrintsTheFrame(int power)
    {
        var writer = (IAbilitySourceWriter)Family;

        writer.TryWriteAbility(Frame(power), "Test Vehicle")!.Value.Call.Should().Be($"WithCrew({power})");
        writer.TryPrintAbility(Frame(power)).Should().Be($"Crew {power}");
        Family.Define(new LineReading("crew", power.ToString()))!.Value.Should().Equal(Frame(power));
    }
}
