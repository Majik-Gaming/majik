using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class LevelBandWorkInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void ALevelBandManaGrantReusesTheTypePass(int otherCreatures)
    {
        var baseline = Measure(otherCreatures, withLeveler: false);
        var active = Measure(otherCreatures, withLeveler: true);
        output.WriteLine($"{otherCreatures} other creatures, no leveler: {baseline.Bytes} B, {baseline.Types} type passes");
        output.WriteLine($"{otherCreatures} other creatures, upper band: {active.Bytes} B, {active.Types} type passes");
        active.Types.Should().BeLessThanOrEqualTo(baseline.Types + 1);
    }

    private static (long Bytes, int Types) Measure(int otherCreatures, bool withLeveler)
    {
        using var game = new TestGame(seed: 71102);
        var permanents = new List<Permanent> { (Permanent)game.Place(game.Alice, "Wastes") };
        for (var i = 0; i < otherCreatures; i++)
            permanents.Add((Permanent)game.Place(game.Alice, "Llanowar Elves"));
        if (withLeveler)
        {
            var leveler = (Permanent)game.Place(game.Alice, "Joraga Treespeaker");
            leveler.Counters.Add(CounterType.Level, 5);
            permanents.Add(leveler);
        }

        var effects = game.Services.Effects;
        void ReadMana()
        {
            effects.BumpGeneration();
            foreach (var permanent in permanents) EffectiveManaAbilities.For(permanent, effects);
        }

        var bytes = AllocationMeasurement.MinimumBytes(ReadMana);
        var types = effects.TypesPasses;
        var nested = effects.NestedFullPasses;
        ReadMana();
        effects.NestedFullPasses.Should().Be(nested);
        return (bytes, effects.TypesPasses - types);
    }
}
