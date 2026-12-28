using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// Project 350928004 — the bound on a supertype read inside the layer pass (CR 613.1d): 24 creatures, half
/// legendary, under 1, 10 and 40 "legendary creatures get +1/+1". One generation runs at most one types pass for
/// each permanent and no full pass inside a pass, and allocates within 5% of as many "creatures get +1/+1" effects
/// plus the types passes. Only counts and allocation are asserted, which do not depend on the machine's load.
/// </summary>
[Trait("Category", "Guard")]
public sealed class SupertypeReadPerformanceTests(ITestOutputHelper output)
{
    private const int Creatures = 24;

    private static (AllocationMeasurement.Samples Bytes, int Types, int Nested) Measure(int statics, ObjectFilter affected)
    {
        using var game = new TestGame();
        var creatures = Enumerable.Range(0, Creatures).Select(i => (Permanent)game.Place(game.Alice,
            new Creature($"Bear {i}", "1G", 2, 2, supertypes: i < Creatures / 2 ? [CardSupertype.Legendary] : null))).ToList();
        var effects = game.Services.Effects;
        for (var i = 0; i < statics; i++)
        {
            var source = (Permanent)game.Place(game.Alice, "Wastes");
            effects.Register(new DefinedStaticEffect(
                ContinuousEffectDef.Of(Selector.Permanents(affected), new LayerPart.PtModify(PtFormula.Of(1, 1))),
                Layer.PT_Modify, source));
        }

        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            foreach (var creature in creatures) effects.Compute(creature);
        }, () => effects.BumpGeneration());

        effects.BumpGeneration();
        var types = effects.TypesPasses;
        var nested = effects.NestedFullPasses;
        foreach (var creature in creatures) effects.Compute(creature);
        return (bytes, effects.TypesPasses - types, effects.NestedFullPasses - nested);
    }

    // What the types passes of one generation allocate by themselves.
    private static long TypesPassBytes()
    {
        using var game = new TestGame();
        var creatures = Enumerable.Range(0, Creatures).Select(i => (Permanent)game.Place(game.Alice,
            new Creature($"Bear {i}", "1G", 2, 2))).ToList();
        var effects = game.Services.Effects;
        effects.Register(TypeEffects.GrantSupertype(creatures[0], CardSupertype.Legendary));
        return AllocationMeasurement.MinimumBytes(() =>
        {
            foreach (var creature in creatures) effects.EffectiveTypes(creature);
        }, () => effects.BumpGeneration());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(40)]
    public void ASupertypeReadInThePass_CostsOneTypesPassForEachPermanent(int statics)
    {
        var creature = ObjectFilter.Is(CardType.Creature);
        var plain = Measure(statics, creature);
        var legendary = Measure(statics, ObjectFilter.Is(CardSupertype.Legendary) & creature);
        var passes = TypesPassBytes();
        var baseline = plain.Bytes.ForGrowthBaseline();
        var measured = legendary.Bytes.AtMost((long)(baseline * 1.05) + passes,
            $"{statics} statics with a supertype against {baseline:N0} bytes without it and {passes:N0} bytes for type reads.");
        output.WriteLine($"{statics} statics: creatures {baseline:N0} bytes, {plain.Types} types passes; legendary "
            + $"{measured:N0} bytes, {legendary.Types} types passes, {legendary.Nested} nested; {Creatures} types passes {passes:N0} bytes");

        legendary.Types.Should().BeLessThanOrEqualTo(Creatures);
        legendary.Nested.Should().Be(0);
    }
}
