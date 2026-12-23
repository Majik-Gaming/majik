using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The reader, the definition and the writer of an attack tax (CR 508.1g-h).</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class AttackTaxWriterTests
{
    private static readonly AttackTaxFamily Family = new();
    private readonly IAbilitySourceWriter _writer = Family;

    private const string Prison = "Creatures can't attack you unless their controller pays {2} for each creature they control that's attacking you.";
    private const string Baird = "Creatures can't attack you or planeswalkers you control unless their controller pays {1} for each of those creatures.";

    private static LineReading? Read(string line, string typeLine = "Enchantment") =>
        Family.Read(Row("Fixture Wall", typeLine, text: line, cost: "{2}{W}", power: null, toughness: null), line);

    [Theory]
    [InlineData(Prison, "Creatures;you;2")]
    [InlineData(Baird, "Creatures;planeswalkers;1")]
    [InlineData("Nonblack creatures can't attack you unless their controller pays {2} for each creature they control that's attacking you.",
        "Nonblack creatures;you;2")]
    [InlineData("Creatures can't attack you or planeswalkers you control unless their controller pays {X} for each of those creatures, where X is the number of enchantments you control.",
        "Creatures;planeswalkers;enchantments you control")]
    [InlineData("Domain — Creatures can't attack you unless their controller pays {X} for each creature they control that's attacking you, where X is the number of basic land types among lands you control.",
        "Creatures;you;Domain basic land types among lands you control")]
    public void RoundTripsThePrintedTaxes(string line, string parameters)
    {
        var reading = Read(line);
        reading.Should().NotBeNull();
        reading!.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line);
        var ability = Family.Define(reading)!.Value.Single().Should().BeOfType<AttackTaxDef>().Which;
        _writer.TryWriteAbility(ability, "Fixture Wall")!.Value.Call.Should().StartWith("WithAbility(new AttackTaxDef(");
    }

    [Theory]
    [InlineData("Creatures can't attack you unless their controller pays {2} for each of those creatures.")]
    [InlineData("Creatures can't attack you or planeswalkers you control unless their controller pays {1} for each creature they control that's attacking you.")]
    [InlineData("Creatures can't attack planeswalkers you control unless their controller pays {1} for each creature they control that's attacking a planeswalker you control.")]
    [InlineData("As long as this creature is untapped, creatures can't attack you or planeswalkers you control unless their controller pays {1} for each of those creatures.")]
    [InlineData("Creatures can't attack you or planeswalkers you control unless their controller pays {W/P} for each of those creatures.")]
    [InlineData("Creatures can't attack you or planeswalkers you control unless their controller pays 2 life for each of those creatures.")]
    [InlineData("Until your next turn, creatures can't attack you unless their controller pays {2} for each of those creatures.")]
    [InlineData("Creatures can't attack unless their controller pays {2} for each creature they control that's attacking you.")]
    [InlineData("Creatures can't attack you unless their controller pays {0} for each creature they control that's attacking you.")]
    [InlineData("Creatures can't attack you unless their controller pays {X} for each creature they control that's attacking you.")]
    [InlineData("Creatures can't attack you unless their controller pays {2} for each creature they control that's attacking you, where X is the number of enchantments you control.")]
    [InlineData("Creatures can't attack you unless their controller pays {2} for each creature they control that's attacking you. They can't block.")]
    [InlineData("Creatures can't block unless their controller pays {2} for each creature they control that's blocking.")]
    [InlineData("This creature can't attack unless you pay {2}.")]
    [InlineData("Enchanted creature can't attack unless its controller pays {3}.")]
    [InlineData("Each creature with one or more counters on it can't attack you or planeswalkers you control unless its controller pays {X}, where X is the number of counters on that creature.")]
    public void RefusesWhatItDoesNotPrintExactly(string line) => Read(line).Should().BeNull();

    [Fact]
    public void TheCountedTaxWritesItsCount() =>
        _writer.TryWriteAbility(new AttackTaxDef(null, true, Quantity.Count(Selector.Permanents(ObjectFilter.YouControl))), "Fixture Wall")!
            .Value.Call.Should().Contain("Quantity.Count(Selector.Permanents(ObjectFilter.YouControl))");
}
