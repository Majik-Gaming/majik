using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class LandAnimationWriterTests
{
    private const string Village = "{1}{G}: This land becomes a 3/3 green Ape creature with trample until end of turn. It's still a land.";

    private static EffectDef.AnimateSelf Animation(string line) =>
        (EffectDef.AnimateSelf)((ActivatedAbilityDef)Read(line)!).Effect;

    private static AbilityDef? Read(string line) =>
        new LandAnimationFamily().Read(Row("Fixture", "Land", line), line) is { } reading
            ? new LandAnimationFamily().Define(reading)!.Value[0]
            : null;

    [Fact]
    public void TheDurationPrintedLastReadsAsTheSameAnimationAndPrintsItsOwnWords()
    {
        var last = Animation(Village);
        var first = Animation("{1}{G}: Until end of turn, this land becomes a 3/3 green Ape creature with trample. It's still a land.");

        last.Should().Be(first with { DurationLast = true });
        LandAnimationFamily.ReadFrame(null, Village).Should().NotBeNull();
        var reading = new LandAnimationFamily().Read(Row("Fixture", "Land", Village), Village)!;
        new LandAnimationFamily().TryRender(reading).Should().Be(Village);
    }

    [Theory]
    [InlineData("{1}: This land becomes a 2/2 creature with all creature types until end of turn. It's still a land.", "")]
    [InlineData("{1}{G}: This land becomes a 4/3 creature with vigilance and all creature types until end of turn. It's still a land.", "Vigilance")]
    public void AllCreatureTypesIsAValueOfTheAnimationAndNotAListOfThem(string line, string keyword)
    {
        var animation = Animation(line);

        animation.AllCreatureTypes.Should().BeTrue();
        animation.Subtypes.Count.Should().Be(0);
        animation.Keywords.Should().Equal(keyword.Length == 0 ? [] : [keyword]);
        var reading = new LandAnimationFamily().Read(Row("Fixture", "Land", line), line)!;
        new LandAnimationFamily().TryRender(reading).Should().Be(line);
    }

    [Theory]
    [InlineData("{1}: This land becomes a 2/2 creature with all creature types. It's still a land.")]
    [InlineData("{1}: This land becomes a 2/2 creature until end of turn. It's still a land. Draw a card.")]
    [InlineData("{1}: This land becomes a 2/2 creature until end of turn.")]
    [InlineData("{1}: This land becomes a 2/2 creature until your next turn. It's still a land.")]
    [InlineData("{1}: Until end of turn, this land becomes a 2/2 creature until end of turn. It's still a land.")]
    [InlineData("{X}: This land becomes a 2/2 creature until end of turn. It's still a land.")]
    [InlineData("{1}, {T}: This land becomes a 2/2 creature until end of turn. It's still a land.")]
    [InlineData("{1}: This land becomes a 2/2 creature with all creature types and vigilance until end of turn. It's still a land.")]
    [InlineData("{1}: This land becomes a 2/2 Elf creature with all creature types until end of turn. It's still a land.")]
    [InlineData("{1}: This land becomes a 2/2 creature with all land types until end of turn. It's still a land.")]
    [InlineData("{1}: This land becomes a 2/2 creature until end of turn with \"Whenever this creature attacks, put a +1/+1 counter on it.\" It's still a land.")]
    public void RefusesAWordingWithNoGame(string line)
    {
        Read(line).Should().BeNull();
        new LandAnimationAttackCounterFamily().Read(Row("Fixture", "Land", line), line).Should().BeNull();
    }
}
