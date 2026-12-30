using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class LevelerSectionsTests
{
    private const string Text = "Level up {1}{G}\nLEVEL 2-3\n3/4\nFlying\nLEVEL 6+\n5/5\nFlying, vigilance";

    private static CardEntity Leveler(string oracle) => new()
    {
        Name = "Level symbol fixture", Layout = "leveler", TypeLine = "Creature — Elf",
        ManaCost = "{G}", Power = "1", Toughness = "2", OracleText = oracle,
    };

    [Fact]
    public void EachLevelSymbolKeepsItsOwnInclusiveRangeSizeAndAbilities()
    {
        var result = DefinitionGenerator.Generate(Leveler(Text));
        result.Refusals.Should().BeEmpty();
        var generated = result.Card!;
        generated.Definition.Layout.Should().Be(Layout.Leveler);
        generated.Lines.Select(line => line.Line).Should().Equal(1, 2, 3, 4, 5, 6, 7);
        generated.Lines[3].Reading.Family.Should().Be("combat-keyword");
        var abilities = generated.Definition.Faces.Single().Abilities;
        var activation = abilities[0].Should().BeOfType<ActivatedAbilityDef>().Subject;
        activation.Costs.Should().Equal(new CostDef.Mana("{1}{G}"));
        activation.Timing.Should().Be(TimingDef.Sorcery);
        activation.Targets.Should().BeEmpty();
        activation.Effect.Should().Be(new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.Level, 1));
        abilities[1].Should().Be(new LevelBandActivation(new PtEffects.Band(2, 3, 3, 4),
            Seq.Of<AbilityDef>(new AbilityDef.Keyword("Flying"))));
        abilities[2].Should().Be(new LevelBandActivation(new PtEffects.Band(6, int.MaxValue, 5, 5),
            Seq.Of<AbilityDef>(new AbilityDef.Keyword("Flying"), new AbilityDef.Keyword("Vigilance"))));
        DefinitionSource.Write(generated).Should().Contain("CardDefinition.Leveler").And.Contain("WithLevelBand");
    }

    [Theory]
    [InlineData("Level up {1}{G}", "Level up {T}")]
    [InlineData("Level up {1}{G}", "Level up {1}{G} or {G}")]
    [InlineData("LEVEL 6+", "LEVEL 3+")]
    [InlineData("LEVEL 6+", "LEVEL 6-10")]
    [InlineData("3/4", "*/*")]
    [InlineData("3/4", "3/4\n3/4")]
    [InlineData("Flying, vigilance", "Flying, an unread keyword")]
    public void AnUnreadOrMisplacedPartRefusesTheWholeLeveler(string before, string after)
    {
        var result = DefinitionGenerator.Generate(Leveler(Text.Replace(before, after, StringComparison.Ordinal)));
        result.Card.Should().BeNull();
        result.Refusals.Should().NotBeEmpty();
    }
}
