using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Services;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The performance bound of #5940 (#3842 plan): the definition card that gives power, toughness and keywords
/// allocates within 5% of the data route, and recomputing the layers scales with the number of sources.</summary>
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

    private enum Route { Data, Definition }
    public enum Bonus { Attached, Attacking, Subtype }

    private AllocationMeasurement.Samples Measure(Route route, int statics, Bonus bonus)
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
            {
                if (route == Route.Definition) game.Place(game.Alice, "Crucible of Fire");
                else
                {
                    var source = game.Place(game.Alice, new Enchantment("Fixture Anthem", "{3}{R}"));
                    game.Services.Effects.Register(PtEffects.Lord(source, CardSubtype.Dragon, power: 3, toughness: 3, includeSelf: true));
                }
            }
            else if (bonus == Bonus.Attacking)
            {
                if (route == Route.Data)
                {
                    var source = game.Place(game.Alice, new Enchantment("Fixture Anthem", "{2}"));
                    game.Services.Effects.Register(AbilityEffects.AttackingCreaturesYouControlHave(source, keyword));
                }
                else
                {
                    var definition = CardDefinition.Enchantment("Fixture Anthem", "{2}")
                        .WithAbility(StaticBonusFamily.GroupKeyword(keyword, attacking: true)).Build();
                    game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
                }
            }
            else if (route == Route.Data)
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
        foreach (var statics in new[] { 1, 10, 40 })
        {
            var data = Measure(Route.Data, statics, bonus).ForGrowthBaseline($"{statics} sources on the data route.");
            var definition = Measure(Route.Definition, statics, bonus).AtMost(data * 105 / 100,
                $"{statics} sources of the definition card against {data:N0} bytes on the data route.");
            output.WriteLine($"{statics} sources: data route {data:N0} bytes, definition card {definition:N0} bytes");
        }

        var none = Measure(Route.Definition, 0, bonus).ForGrowthBaseline("Board with no bonus sources.");
        var half = Measure(Route.Definition, 20, bonus).ForGrowthBaseline("Board with 20 bonus sources.");
        var full = Measure(Route.Definition, 40, bonus).AtMost(none + 2 * (half - none) + none / 10,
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

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void SoleCreatureBonusesShareTheCountAcrossSourcesAndRecipients(int sources)
    {
        using var game = new TestGame(seed: 11);
        for (var index = 0; index < sources; index++) game.Place(game.Alice, "Homicidal Seclusion");
        var creatures = Enumerable.Range(0, Math.Max(1, sources))
            .Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        game.Place(game.Alice, "Forest");

        var effects = game.Services.Effects;
        var before = effects.SharedCountsTaken;
        var expected = sources == 1 ? 5 : 2;
        foreach (var creature in creatures) creature.GetEffectivePower().Should().Be(expected);
        (effects.SharedCountsTaken - before).Should().Be(sources == 0 ? 0 : 1);

        void ReadCached()
        {
            var total = 0;
            foreach (var creature in creatures) total += creature.GetEffectivePower();
            GC.KeepAlive(total);
        }
        ReadCached();
        var bytes = AllocationMeasurement.MeasureBytes(ReadCached).ForGrowthBaseline("unchanged board and characteristics");
        output.WriteLine($"{sources} sources, {creatures.Length} creatures, {effects.SharedCountsTaken - before} uncached counts, {bytes} bytes on a warmed read");
    }
}
