using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Services;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Recomputing the layers for a board of creatures scales with the number of
/// sources of a bonus (#5940).</summary>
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

    public enum Bonus { Attached, Attacking, Subtype }

    private AllocationMeasurement.Samples Measure(int statics, Bonus bonus)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        var creatures = Enumerable.Range(0, Creatures).Select(i => (Permanent)game.Place(game.Alice,
            bonus == Bonus.Subtype && i < Creatures / 2 ? "Shivan Dragon" : "Grizzly Bears")).ToList();
        var keyword = bonus == Bonus.Attacking ? "Double strike" : "Trample";
        if (bonus == Bonus.Attacking) LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, creatures.Take(Creatures / 2).ToArray()));
        for (var i = 0; i < statics; i++)
        {
            using var scope = game.Game.EnterScope();
            if (bonus == Bonus.Subtype)
                game.Place(game.Alice, "Crucible of Fire");
            else if (bonus == Bonus.Attacking)
            {
                var definition = CardDefinition.Enchantment("Fixture Anthem", "{2}")
                    .WithAbility(StaticBonusFamily.GroupKeyword(keyword, attacking: true)).Build();
                game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
            }
            else
            {
                var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(Wing(), game.Alice));
                source.AttachTo(creatures[i]);
            }
        }

        void Pass()
        {
            CountersService.Add(creatures[0], CounterType.PlusOnePlusOne, 1);
            var sum = 0;
            foreach (var creature in creatures)
            {
                sum += creature.GetEffectivePower() + creature.GetEffectiveToughness();
                if (bonus != Bonus.Subtype && creature.HasEffectiveKeyword(keyword)) sum++;
            }
            GC.KeepAlive(sum);
        }

        for (var i = 0; i < Warmup; i++) Pass();
        var bytes = AllocationMeasurement.MeasureBytes(Pass);
        Benchmark.Within(TimeSpan.FromMinutes(1), () =>
        {
            for (var i = 0; i < Passes; i++) Pass();
        });
        if (bonus == Bonus.Subtype)
        {
            var expected = 5 + 3 * statics;
            creatures.Skip(1).Take(Creatures / 2 - 1).Should().OnlyContain(dragon => dragon.GetEffectivePower() == expected);
            creatures.Skip(Creatures / 2).Should().OnlyContain(bear => bear.GetEffectivePower() == 2);
        }
        else if (statics > 0)
        {
            var recipients = bonus == Bonus.Attacking ? Creatures / 2 : statics;
            creatures.Count(creature => creature.HasEffectiveKeyword(keyword)).Should().Be(recipients);
        }
        return bytes;
    }

    [Theory]
    [InlineData(Bonus.Attached)]
    [InlineData(Bonus.Attacking)]
    [InlineData(Bonus.Subtype)]
    public void DefinitionBonusesScaleWhenSourcesDouble(Bonus bonus)
    {
        var none = Measure(0, bonus).ForGrowthBaseline("Board with no bonus sources.");
        var half = Measure(20, bonus).ForGrowthBaseline("Board with 20 bonus sources.");
        var full = Measure(40, bonus).AtMost(none + 2 * (half - none) + none / 10,
            $"Board with 40 bonus sources against {none:N0} bytes for zero and {half:N0} for 20.");
        output.WriteLine($"0 / 20 / 40 sources: {none:N0} / {half:N0} / {full:N0} bytes");
    }

    // Many creatures under many sources for any group: each pass is linear in sources times creatures.
    [Theory]
    [InlineData("of other_green_creatures_you_control +1/+1")]
    [InlineData("of other_green_creatures_you_control trample")]
    [InlineData("of creatures_you_control_with_counters_on_them +1/+1")]
    [InlineData("turn-hexproof creatures_you_control")]
    public void ManySourcesForAnyGroup_GrowLinearlyOverManyCreatures(string parameters)
    {
        (double Ms, AllocationMeasurement.Samples Bytes) Run(int sources)
        {
            using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
            var keyword = parameters.StartsWith("turn-hexproof ", StringComparison.Ordinal) ? "Hexproof" : "Trample";
            var creatures = Enumerable.Range(0, 2 * Creatures)
                .Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToList();
            for (var i = 0; i < sources; i++)
            {
                using var scope = game.Game.EnterScope();
                var definition = CardDefinition.Enchantment("Fixture Anthem", "{2}");
                foreach (var ability in new StaticBonusFamily().Define(new Majik.Core.CardText.LineReading("static-bonus", parameters))!)
                    definition.WithAbility(ability);
                game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
            }

            void Pass()
            {
                CountersService.Add(creatures[0], CounterType.PlusOnePlusOne, 1);
                var sum = 0;
                foreach (var creature in creatures)
                    sum += creature.GetEffectivePower() + creature.GetEffectiveToughness() + (creature.HasEffectiveKeyword(keyword) ? 1 : 0);
                GC.KeepAlive(sum);
            }

            for (var i = 0; i < Warmup; i++) Pass();
            var bytes = AllocationMeasurement.MeasureBytes(Pass);
            var elapsed = TimeSpan.Zero;
            Benchmark.Within(TimeSpan.FromMinutes(1), () =>
            {
                for (var i = 0; i < Passes; i++) Pass();
            }, time => elapsed = time);
            return (elapsed.TotalMilliseconds / Passes, bytes);
        }

        var (noneTime, noneSamples) = Run(0);
        var none = noneSamples.ForGrowthBaseline("Board with no group bonus sources.");
        var (halfTime, halfSamples) = Run(5);
        var half = halfSamples.ForGrowthBaseline("Board with 5 group bonus sources.");
        var (fullTime, fullSamples) = Run(10);
        var full = fullSamples.AtMost(none + 2 * (half - none) + none / 10,
            $"Board with 10 group bonus sources against {none:N0} bytes for zero and {half:N0} for 5.");
        output.WriteLine($"{parameters}: 200 creatures; 0 sources {noneTime:0.00} ms {none:N0} B; "
            + $"5 sources {halfTime:0.00} ms {half:N0} B; 10 sources {fullTime:0.00} ms {full:N0} B");
    }

    // CR 613.4c: a counted bonus takes its count once for each player in a layer pass, not once for each creature
    // it changes, and no more for ten sources than for one.
    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    public void ACountedBonus_CountsOnceForAllItsCreaturesAndSources(int sources)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        var creatures = Enumerable.Range(0, 2 * Creatures)
            .Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToList();
        game.Place(game.Alice, "Sol Ring");
        for (var i = 0; i < sources; i++)
        {
            using var scope = game.Game.EnterScope();
            var definition = CardDefinition.Enchantment("Fixture Anthem", "{2}");
            foreach (var ability in new StaticCountBonusFamily().Define(new Majik.Core.CardText.LineReading(
                StaticCountBonusFamily.FamilyName, "of:creatures_you_control +1/+1; artifact you control"))!)
                definition.WithAbility(ability);
            game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice));
        }
        var effects = game.Services.Effects;
        game.Place(game.Alice, "Forest");

        var before = effects.SharedCountsTaken;
        creatures.Should().OnlyContain(creature => creature.GetEffectivePower() == 2 + sources);
        var taken = effects.SharedCountsTaken - before;

        output.WriteLine($"200 creatures, {sources} sources: the count was taken {taken} time(s)");
        taken.Should().Be(1);
    }
}
