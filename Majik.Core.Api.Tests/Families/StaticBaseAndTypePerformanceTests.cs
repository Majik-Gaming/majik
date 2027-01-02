using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Services;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class StaticBaseAndTypePerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void SettingBaseSizeAndTypeScalesWhenCreaturesDouble()
    {
        var anthem = Measure(40, "Glorious Anthem").ForGrowthBaseline("An anthem over 40 creatures.");
        var group = Measure(40);
        output.WriteLine($"{group.ObservedBytes} bytes for 40 creatures with Kudo, {anthem} with Glorious Anthem.");
        group.AtMost(anthem * 12 / 10, $"Base type and size for 40 creatures against {anthem:N0} bytes for an anthem.");
        var half = Measure(20).ForGrowthBaseline("Base type and size for 20 creatures.");
        group.AtMost(half * 23 / 10, $"Base type and size for 40 creatures against {half:N0} bytes for 20.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void ReadingLandTypesSharesTheOrderedPass(int count)
    {
        using var game = new TestGame();
        var lands = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, "Bayou")).ToArray();
        Read();
        game.Services.Effects.TypePasses.Should().Be(0);
        var ordinary = AllocationMeasurement.MeasureBytes(Read).ForGrowthBaseline("Warm reads without a land type effect.");

        game.Enter(game.Alice, "Urborg, Tomb of Yawgmoth");
        game.Enter(game.Alice, "Harbinger of the Seas");
        Read();
        var before = game.Services.Effects.TypePasses;
        game.Services.Effects.BumpGeneration();
        Read();
        var ordered = game.Services.Effects.TypePasses;
        (ordered - before).Should().Be(count == 0 ? 0 : 1);
        var bytes = AllocationMeasurement.MeasureBytes(Read).ForGrowthBaseline("Warm reads with two land type effects.");
        game.Services.Effects.TypePasses.Should().Be(ordered);
        var capture = LegacyBoard.Capture(game.Game);
        _ = LayerEngine.Compute(capture.Board, capture.Effects, out var work);
        work.Pairs.Should().BeInRange(1, 4, "the same two effects are ordered regardless of land count");
        var applications = LegacyBoard.ReadTypeLayer(game.Game).Applications;
        var affected = lands.Sum(land => applications.TryGetValue(land.Ref, out var steps) ? steps.Count : 0);
        affected.Should().Be(count, "Harbinger applies once per land and suppresses Urborg before its grant applies");
        output.WriteLine($"{count} lands: {ordinary} bytes without land type effects, {bytes} with two. "
            + $"{ordered - before} live type passes, {work.Pairs} dependency comparisons, {affected} changes to the sampled lands.");

        void Read()
        {
            foreach (var land in lands)
            {
                _ = game.Services.Effects.EffectiveSubtypes(land);
                _ = game.Services.Effects.Compute(land);
            }
        }
    }

    private AllocationMeasurement.Samples Measure(int count, string name = "Kudo, King Among Bears")
    {
        using var game = new TestGame();
        var creatures = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, "Llanowar Elves")).ToArray();
        game.Place(game.Alice, name);

        int Pass()
        {
            CountersService.Add(creatures[0], CounterType.PlusOnePlusOne);
            var sum = 0;
            foreach (var creature in creatures)
                sum += creature.GetEffectivePower() + creature.GetEffectiveToughness()
                    + (CurrentCharacteristics.HasSubtype(creature, CardSubtype.Bear) ? 1 : 0);
            return sum;
        }

        for (var i = 0; i < 10; i++) Pass();
        var bytes = AllocationMeasurement.MeasureBytes(() => Pass());
        Benchmark.Within(TimeSpan.FromMinutes(1), () =>
        {
            for (var i = 0; i < 50; i++) Pass();
        }, time => output.WriteLine($"{count} creatures: {time.TotalMilliseconds:F2} ms for 50 passes"));
        creatures[1].GetEffectivePower().Should().Be(2);
        CurrentCharacteristics.HasSubtype(creatures[1], CardSubtype.Bear).Should().Be(name != "Glorious Anthem");
        return bytes;
    }
}
