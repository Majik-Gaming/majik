using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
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
/// (elapsed time and allocated bytes, mean of 20 after warm-up) are written to the test output; only the allocation is asserted,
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
    public enum Bonus { Attached, Attacking, Subtype }

    private (double Ms, long Bytes) Measure(Route route, int statics, Bonus bonus)
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library));
        var creatures = Enumerable.Range(0, Creatures).Select(i => (Permanent)game.Place(game.Alice,
            bonus == Bonus.Subtype && i < Creatures / 2 ? "Shivan Dragon" : "Grizzly Bears")).ToList();
        var keyword = bonus == Bonus.Attacking ? "Double strike" : "Trample";
        if (bonus == Bonus.Attacking) LiveAttack.Announce(LiveAttack.Declare(game.Alice, game.Bob, creatures.Take(Creatures / 2).ToArray()));
        for (var i = 0; route != Route.None && i < statics; i++)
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

        long Pass()
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            CountersService.Add(creatures[0], CounterType.PlusOnePlusOne, 1);
            var sum = 0;
            foreach (var creature in creatures)
            {
                sum += creature.GetEffectivePower() + creature.GetEffectiveToughness();
                if (bonus != Bonus.Subtype && creature.HasEffectiveKeyword(keyword)) sum++;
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
        if (bonus == Bonus.Subtype)
        {
            var expected = 5 + 3 * statics;
            creatures.Skip(1).Take(Creatures / 2 - 1).Should().OnlyContain(dragon => dragon.GetEffectivePower() == expected);
            creatures.Skip(Creatures / 2).Should().OnlyContain(bear => bear.GetEffectivePower() == 2);
        }
        else if (route != Route.None)
        {
            var recipients = bonus == Bonus.Attacking ? Creatures / 2 : statics;
            creatures.Count(creature => creature.HasEffectiveKeyword(keyword)).Should().Be(recipients);
        }
        return (elapsed.TotalMilliseconds / Passes, bytes / Passes);
    }

    [Theory]
    [InlineData(Bonus.Attached)]
    [InlineData(Bonus.Attacking)]
    [InlineData(Bonus.Subtype)]
    public void TheDefinitionCard_CostsWithin5PercentOfTheDataRoute_AndGrowsLinearly(Bonus bonus)
    {
        var none = Measure(Route.None, 0, bonus);
        output.WriteLine($"0 statics: {none.Ms:0.00} ms, {none.Bytes:N0} bytes");
        var growth = new Dictionary<int, (double Ms, long Bytes)>();
        foreach (var statics in new[] { 1, 10, 40 })
        {
            var data = Measure(Route.Data, statics, bonus);
            var definition = Measure(Route.Definition, statics, bonus);
            growth[statics] = definition;
            output.WriteLine($"{statics} statics: data route {data.Ms:0.00} ms, {data.Bytes:N0} bytes; "
                + $"definition card {definition.Ms:0.00} ms, {definition.Bytes:N0} bytes "
                + $"({(double)definition.Bytes / data.Bytes - 1:+0.00%;-0.00%;0.00%})");
            definition.Bytes.Should().BeLessThanOrEqualTo((long)(data.Bytes * 1.05),
                $"{statics} statics: the definition card allocates within 5% of the data route");
        }

        // Linear: ten times the statics costs no more than ten times the cost of the first (above the empty board's).
        var perStatic1 = growth[1].Bytes - none.Bytes;
        (growth[10].Bytes - none.Bytes).Should().BeLessThanOrEqualTo(10 * perStatic1 + none.Bytes / 10, "1 to 10 statics is no faster than linear");
        (growth[40].Bytes - none.Bytes).Should().BeLessThanOrEqualTo(4 * (growth[10].Bytes - none.Bytes) + none.Bytes / 10, "10 to 40 statics is no faster than linear");
    }

    // Many creatures under many sources for any group: each pass is linear in sources times creatures.
    [Theory]
    [InlineData("of other_green_creatures_you_control +1/+1")]
    [InlineData("of other_green_creatures_you_control trample")]
    [InlineData("of creatures_you_control_with_counters_on_them +1/+1")]
    [InlineData("turn-hexproof creatures_you_control")]
    public void ManySourcesForAnyGroup_GrowLinearlyOverManyCreatures(string parameters)
    {
        (double Ms, long Bytes) Run(int sources)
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

            long Pass()
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                CountersService.Add(creatures[0], CounterType.PlusOnePlusOne, 1);
                var sum = 0;
                foreach (var creature in creatures)
                    sum += creature.GetEffectivePower() + creature.GetEffectiveToughness() + (creature.HasEffectiveKeyword(keyword) ? 1 : 0);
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
            return (elapsed.TotalMilliseconds / Passes, bytes / Passes);
        }

        var none = Run(0);
        var one = Run(1);
        var ten = Run(10);
        output.WriteLine($"{parameters}: 200 creatures; 0 sources {none.Ms:0.00} ms {none.Bytes:N0} B; "
            + $"1 source {one.Ms:0.00} ms {one.Bytes:N0} B; 10 sources {ten.Ms:0.00} ms {ten.Bytes:N0} B");
        (ten.Bytes - none.Bytes).Should().BeLessThanOrEqualTo(10 * (one.Bytes - none.Bytes) + none.Bytes / 10,
            "1 to 10 sources is no faster than linear");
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
