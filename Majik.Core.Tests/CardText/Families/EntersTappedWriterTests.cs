using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class EntersTappedWriterTests
{
    private static readonly EntersTappedFamily Family = new();

    [Theory]
    [InlineData("land", "Land")]
    [InlineData("artifact", "Artifact")]
    [InlineData("creature", "Creature")]
    [InlineData("enchantment", "Enchantment")]
    [InlineData("permanent", "Artifact")]
    public void EverySelfWording_WritesTheSameReplacement(string self, string type)
    {
        var card = Written(Row("Zz Fixture Permanent", type, $"This {self} enters tapped.",
            cost: type == "Land" ? null : "{1}", power: type == "Creature" ? "2" : null,
            toughness: type == "Creature" ? "2" : null));

        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().BeOfType<EntersTappedDef>();
        DefinitionSource.Write(card).Should().Contain("WithAbility(new EntersTappedDef())");
    }

    /// <summary>"[Own name] enters tapped." writes the same replacement as the "This [permanent]" wording.</summary>
    [Theory]
    [InlineData("Land", "Zz Fixture Land")]
    [InlineData("Artifact", "Zz Fixture Lotus")]
    [InlineData("Creature", "Zz Fixture Creature")]
    public void TheOwnNameWording_WritesTheSameReplacement(string type, string name)
    {
        var card = Written(Row(name, type, $"{name} enters tapped.",
            cost: type == "Land" ? null : "{1}", power: type == "Creature" ? "2" : null,
            toughness: type == "Creature" ? "2" : null));

        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().BeOfType<EntersTappedDef>();
        DefinitionSource.Write(card).Should().Contain("WithAbility(new EntersTappedDef())");
    }

    [Theory]
    [InlineData("This land enters tapped unless you control a Forest.")]
    [InlineData("This land enters tapped and with two charge counters on it.")]
    [InlineData("This artifact enters tapped.\n")]
    public void ExtraText_IsOutsideTheShape(string text) => Family.Read(null, text).Should().BeNull();

    [Theory]
    [InlineData("another-family", "this", "land", null)]
    [InlineData("enters-tapped", "another", "land", null)]
    [InlineData("enters-tapped", "this", "player", null)]
    [InlineData("enters-tapped", "this", "land", "unless you control a Forest")]
    [InlineData("enters-tapped", "name", "land", null)]
    [InlineData("enters-tapped", "name", "~", "unless you control a Forest")]
    public void UnsupportedReadings_HaveNoDefinition(string family, string parameters, string self, string? rest) =>
        Family.Define(new LineReading(family, parameters, self, rest)).Should().BeNull();
}
