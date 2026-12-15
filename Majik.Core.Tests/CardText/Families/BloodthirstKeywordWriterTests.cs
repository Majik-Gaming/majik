using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the source writers and generated definition")]
public sealed class BloodthirstKeywordWriterTests
{
    [Fact]
    public void BloodscaleProwlerGeneratesBloodthirstOne()
    {
        var text = FileOf(Pool("Bloodscale Prowler"));
        text.Should().Contain(".WithKeyword(\"Bloodthirst\", 1)").And.NotContain("Bloodthirst 1");
    }

    [Theory]
    [InlineData("Bloodthirst", 0, typeof(BushidoKeywordFamily), "WithKeyword(\"Bloodthirst\", 0)")]
    [InlineData("Bloodthirst", 2147483647, typeof(BushidoKeywordFamily), "WithKeyword(\"Bloodthirst\", 2147483647)")]
    [InlineData("Bloodthirst", null, typeof(CombatKeywordFamily), "WithKeyword(\"Bloodthirst\")")]
    [InlineData("Bushido", 2, typeof(BushidoKeywordFamily), "WithKeyword(\"Bushido\", 2)")]
    [InlineData("Soulshift", 0, typeof(BushidoKeywordFamily), "WithKeyword(\"Soulshift\", 0)")]
    public void EachShapeUsesOneWriterWithInvariantOutput(string name, int? value, Type writer, string call)
    {
        var prior = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            var ability = new AbilityDef.Keyword(name) { Value = value };
            AbilitySource.Writers.Where(w => w.Writer.TryWriteAbility(ability, "Fixture") is not null)
                .Should().ContainSingle().Which.Type.Should().Be(writer);
            AbilitySource.Write("Fixture", 0, ability, AbilitySource.Writers).Call.Should().Be(call);
        }
        finally
        {
            CultureInfo.CurrentCulture = prior;
        }
    }

    [Theory]
    [InlineData("Bloodthirst", -1)]
    [InlineData("Flying", 1)]
    [InlineData("Prowess", 1)]
    public void UnsupportedNumericMarkersAreRefused(string name, int value) =>
        Assert.Throws<NotSupportedException>(() => DefinitionSource.Write(Hand(new AbilityDef.Keyword(name) { Value = value })));

    [Fact]
    public void XUsesTheMarkerBuilderAndRestoresItsParameter()
    {
        var generated = Written(Row("Fixture", text: "Bloodthirst X"));
        var ability = generated.Definition.Faces[0].Abilities.Should().ContainSingle().Which;
        var call = AbilitySource.Write("Fixture", 0, ability, AbilitySource.Writers);
        call.Call.Should().Be("WithKeyword(\"Bloodthirst\")");

        using var game = new TestGame();
        var definition = CardDefinition.Creature("Fixture", "{1}", 2, 2).WithKeyword("Bloodthirst").Build();
        definition.Faces[0].Abilities.Should().Equal(generated.Definition.Faces[0].Abilities);
        var card = (Permanent)DefinitionBuild.Build(definition, game.Alice);
        card.Abilities.OfType<KeywordAbility>().Should().ContainSingle(k => k.Keyword == "Bloodthirst")
            .Which.Parameter.Should().Be("X");
    }
}
