using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The performance bound of #5940 (#3842 plan): a static ability of a permanent is on the path of every layer pass, so the
/// definition card that gives power, toughness and keywords costs within 5% of the data route in allocated bytes, and
/// the cost grows no faster than linearly from 1 to 10 to 40 statics. Warm passes of 100 creatures: a counter is placed
/// (which invalidates the layer pass), then the power, the toughness and one keyword of each creature are read. The numbers
/// (CPU and allocated bytes, mean of 20 after warm-up) are written to the test output; only the allocation is asserted,
/// since it does not depend on the machine's load.
/// </summary>
[Trait("Category", "Guard")]
public sealed class StaticBonusPerformanceTests(ITestOutputHelper output)
{
    private const int Creatures = 100;
    private const int Passes = 20;
    private const int Warmup = 5;

    private static CardDefinition Wing() => CardDefinition.Artifact("Fixture Wing", "{2}")
        .WithSubtypes(CardSubtype.Equipment)
        .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector_AttachedTo,
            new LayerPart.PtModify(PtFormula.Of(1, 1)),
            new LayerPart.Abilities(AbilityChange.AddKeywords("Trample")))))
        .Build();

    private static readonly Majik.Core.Targeting.Selector Selector_AttachedTo = Majik.Core.Targeting.Selector.AttachedTo;

    private enum Route { None, Data, Definition }

    private (double Ms, long Bytes) Measure(Route route, int statics)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        var creatures = Enumerable.Range(0, Creatures).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToList();
        for (var i = 0; route != Route.None && i < statics; i++)
        {
            using var scope = game.Game.EnterScope();
            if (route == Route.Data)
            {
                var source = (Permanent)game.Place(game.Alice, "Sol Ring");
                game.Services.Effects.Register(PtEffects.AttachedBoost(source, 1, 1));
                game.Services.Effects.Register(PtEffects.AttachedBoost(source, grantedKeywords: ["Trample"], layer: Layer.Abilities));
                source.AttachTo(creatures[i]);
            }
            else
            {
                var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(Wing(), game.Alice));
                source.AttachTo(creatures[i]);
            }
        }

        long Pass()
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            CountersService.Add(creatures[0], CounterType.PlusOnePlusOne, 1);
            var sum = 0;
            foreach (var creature in creatures)
            {
                sum += creature.GetEffectivePower() + creature.GetEffectiveToughness();
                if (creature.HasEffectiveKeyword("Trample")) sum++;
            }
            GC.KeepAlive(sum);
            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        for (var i = 0; i < Warmup; i++) Pass();
        long bytes = 0;
        var elapsed = TimeSpan.Zero;
        Benchmark.Within(TimeSpan.FromMinutes(1), () =>
        {
            bytes = 0;
            for (var i = 0; i < Passes; i++) bytes += Pass();
        }, time => elapsed = time);
        if (route != Route.None)
        {
            creatures[0].HasEffectiveKeyword("Trample").Should().BeTrue("the first creature is equipped");
            creatures[statics - 1].HasEffectiveKeyword("Trample").Should().BeTrue();
            creatures[statics].HasEffectiveKeyword("Trample").Should().BeFalse("and the next one is not");
        }
        return (elapsed.TotalMilliseconds / Passes, bytes / Passes);
    }

    [Fact]
    public void TheDefinitionCard_CostsWithin5PercentOfTheDataRoute_AndGrowsLinearly()
    {
        var none = Measure(Route.None, 0);
        output.WriteLine($"0 statics: {none.Ms:0.00} ms, {none.Bytes / 1024.0:0} KB");
        var growth = new Dictionary<int, (double Ms, long Bytes)>();
        foreach (var statics in new[] { 1, 10, 40 })
        {
            var data = Measure(Route.Data, statics);
            var definition = Measure(Route.Definition, statics);
            growth[statics] = definition;
            output.WriteLine($"{statics} statics: data route {data.Ms:0.00} ms, {data.Bytes / 1024.0:0} KB; "
                + $"definition card {definition.Ms:0.00} ms, {definition.Bytes / 1024.0:0} KB "
                + $"({(double)definition.Bytes / data.Bytes - 1:+0.0%;-0.0%} bytes)");
            definition.Bytes.Should().BeLessThanOrEqualTo((long)(data.Bytes * 1.05),
                $"{statics} statics: the definition card allocates within 5% of the data route");
        }

        // Linear: ten times the statics costs no more than ten times the cost of the first (above the empty board's).
        var perStatic1 = growth[1].Bytes - none.Bytes;
        (growth[10].Bytes - none.Bytes).Should().BeLessThanOrEqualTo(10 * perStatic1 + none.Bytes / 10, "1 to 10 statics is no faster than linear");
        (growth[40].Bytes - none.Bytes).Should().BeLessThanOrEqualTo(4 * (growth[10].Bytes - none.Bytes) + none.Bytes / 10, "10 to 40 statics is no faster than linear");
    }
}
