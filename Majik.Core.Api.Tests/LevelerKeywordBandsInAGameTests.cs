using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 702.87 and 711.2. Play the printed cost, both edges of each band, and a return to the lower band,
/// with a power and toughness modifier already on the battlefield.</summary>
[Trait("NotAGuard", "plays the listed cards through the shared combat scenarios")]
public sealed class LevelerKeywordBandsInAGameTests
{
    private sealed record Band(int Min, int Max, int Power, int Toughness, params string[] Keywords);
    private sealed record Leveler(string Name, string Cast, int Power, int Toughness, string Price, Band Lower, Band Upper);

    private static readonly Leveler[] Printed =
    [
        new("Beastbreaker of Bala Ged", "{1}{G}", 2, 2, "{2}{G}", new(1, 3, 4, 4), new(4, int.MaxValue, 6, 6, "Trample")),
        new("Caravan Escort", "{W}", 1, 1, "{2}", new(1, 4, 2, 2), new(5, int.MaxValue, 5, 5, "First strike")),
        new("Hada Spy Patrol", "{1}{U}", 1, 1, "{2}{U}", new(1, 2, 2, 2, "Unblockable"), new(3, int.MaxValue, 3, 3, "Shroud", "Unblockable")),
        new("Halimar Wavewatch", "{1}{U}", 0, 3, "{2}", new(1, 4, 0, 6), new(5, int.MaxValue, 6, 6, "Islandwalk")),
        new("Ikiral Outrider", "{1}{W}", 1, 2, "{4}", new(1, 3, 2, 6, "Vigilance"), new(4, int.MaxValue, 3, 10, "Vigilance")),
        new("Knight of Cliffhaven", "{1}{W}", 2, 2, "{3}", new(1, 3, 2, 3, "Flying"), new(4, int.MaxValue, 4, 4, "Flying", "Vigilance")),
        new("Nirkana Cutthroat", "{2}{B}", 3, 2, "{2}{B}", new(1, 2, 4, 3, "Deathtouch"), new(3, int.MaxValue, 5, 4, "First strike", "Deathtouch")),
        new("Skywatcher Adept", "{U}", 1, 1, "{3}", new(1, 2, 2, 2, "Flying"), new(3, int.MaxValue, 4, 2, "Flying")),
        new("Student of Warfare", "{W}", 1, 1, "{W}", new(2, 6, 3, 3, "First strike"), new(7, int.MaxValue, 4, 4, "Double strike")),
        new("Transcendent Master", "{1}{W}{W}", 3, 3, "{1}", new(6, 11, 6, 6, "Lifelink"), new(12, int.MaxValue, 9, 9, "Lifelink", "Indestructible")),
    ];

    public static TheoryData<string, int> Cards()
    {
        var rows = new TheoryData<string, int>();
        foreach (var card in CardFilter.Current.OfOrFirst(Printed, card => card.Name))
        {
            rows.Add(card.Name, 2);
            rows.Add(card.Name, 4);
        }
        return rows;
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    [Validates("Beastbreaker of Bala Ged", 1)]
    [Validates("Beastbreaker of Bala Ged", 2)]
    [Validates("Beastbreaker of Bala Ged", 3)]
    [Validates("Beastbreaker of Bala Ged", 4)]
    [Validates("Beastbreaker of Bala Ged", 5)]
    [Validates("Beastbreaker of Bala Ged", 6)]
    [Validates("Caravan Escort", 1)]
    [Validates("Caravan Escort", 2)]
    [Validates("Caravan Escort", 3)]
    [Validates("Caravan Escort", 4)]
    [Validates("Caravan Escort", 5)]
    [Validates("Caravan Escort", 6)]
    [Validates("Hada Spy Patrol", 1)]
    [Validates("Hada Spy Patrol", 2)]
    [Validates("Hada Spy Patrol", 3)]
    [Validates("Hada Spy Patrol", 4)]
    [Validates("Hada Spy Patrol", 5)]
    [Validates("Hada Spy Patrol", 6)]
    [Validates("Hada Spy Patrol", 7)]
    [Validates("Hada Spy Patrol", 8)]
    [Validates("Halimar Wavewatch", 1)]
    [Validates("Halimar Wavewatch", 2)]
    [Validates("Halimar Wavewatch", 3)]
    [Validates("Halimar Wavewatch", 4)]
    [Validates("Halimar Wavewatch", 5)]
    [Validates("Halimar Wavewatch", 6)]
    [Validates("Ikiral Outrider", 1)]
    [Validates("Ikiral Outrider", 2)]
    [Validates("Ikiral Outrider", 3)]
    [Validates("Ikiral Outrider", 4)]
    [Validates("Ikiral Outrider", 5)]
    [Validates("Ikiral Outrider", 6)]
    [Validates("Ikiral Outrider", 7)]
    [Validates("Knight of Cliffhaven", 1)]
    [Validates("Knight of Cliffhaven", 2)]
    [Validates("Knight of Cliffhaven", 3)]
    [Validates("Knight of Cliffhaven", 4)]
    [Validates("Knight of Cliffhaven", 5)]
    [Validates("Knight of Cliffhaven", 6)]
    [Validates("Knight of Cliffhaven", 7)]
    [Validates("Nirkana Cutthroat", 1)]
    [Validates("Nirkana Cutthroat", 2)]
    [Validates("Nirkana Cutthroat", 3)]
    [Validates("Nirkana Cutthroat", 4)]
    [Validates("Nirkana Cutthroat", 5)]
    [Validates("Nirkana Cutthroat", 6)]
    [Validates("Nirkana Cutthroat", 7)]
    [Validates("Skywatcher Adept", 1)]
    [Validates("Skywatcher Adept", 2)]
    [Validates("Skywatcher Adept", 3)]
    [Validates("Skywatcher Adept", 4)]
    [Validates("Skywatcher Adept", 5)]
    [Validates("Skywatcher Adept", 6)]
    [Validates("Skywatcher Adept", 7)]
    [Validates("Student of Warfare", 1)]
    [Validates("Student of Warfare", 2)]
    [Validates("Student of Warfare", 3)]
    [Validates("Student of Warfare", 4)]
    [Validates("Student of Warfare", 5)]
    [Validates("Student of Warfare", 6)]
    [Validates("Student of Warfare", 7)]
    [Validates("Transcendent Master", 1)]
    [Validates("Transcendent Master", 2)]
    [Validates("Transcendent Master", 3)]
    [Validates("Transcendent Master", 4)]
    [Validates("Transcendent Master", 5)]
    [Validates("Transcendent Master", 6)]
    [Validates("Transcendent Master", 7)]
    public async Task PrintedLevelerCastsLevelsAndChangesWithItsCounters(string name, int seats)
    {
        var printed = Printed.Single(card => card.Name == name);
        var library = new TestSeat(Deck: ["Wastes", "Wastes", "Wastes"]);
        using var game = new TestGame(library, library, seats == 4 ? library : null, dave: seats == 4 ? library : null);
        game.Place(game.Alice, "Glorious Anthem");
        var bear = (Creature)game.Place(game.Bob, "Grizzly Bears");
        var flier = (Creature)game.Place(game.Bob, "Wind Drake");
        game.Place(game.Bob, "Island");
        var source = (Creature)game.Place(game.Alice, name, ZoneType.Hand);
        source.Definition!.Layout.Should().Be(Layout.Leveler);
        (source.Power, source.Toughness).Should().Be((printed.Power, printed.Toughness));

        game.AddMana(game.Alice, printed.Cast);
        (await game.CastAsync(game.Alice, source)).Should().BeTrue();
        await game.ResolveAsync();
        Check(new(0, 0, printed.Power, printed.Toughness));

        var activation = source.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which;
        activation.IsSorcerySpeed.Should().BeTrue();
        activation.Costs.Should().ContainSingle().Which.Should().BeOfType<ManaCostCost>()
            .Which.Cost.Should().Be(ManaCost.Parse(printed.Price));
        var activator = seats == 4 ? game.Bob : game.Alice;
        var control = ControlEffects.Gain(source, activator);
        game.Services.Effects.Register(control);
        game.SetTurn(activator);
        game.AddMana(activator, printed.Price);
        (await game.ActivateAsync(activator, activation)).Should().BeTrue();
        await game.ResolveAsync();
        source.Counters.Count(CounterType.Level).Should().Be(1);
        activator.ManaPool.Total.Should().Be(0);
        game.Services.Effects.Unregister(control);

        var (lower, upper) = (printed.Lower, printed.Upper);
        foreach (var level in new[] { lower.Min - 1, lower.Min, lower.Max, upper.Min - 1, upper.Min, upper.Min + 1, lower.Max })
        {
            var change = level - source.Counters.Count(CounterType.Level);
            if (change < 0) source.Counters.Remove(CounterType.Level, -change);
            if (change > 0) source.Counters.Add(CounterType.Level, change);
            var expected = level >= upper.Min ? upper : level >= lower.Min && level <= lower.Max
                ? lower : new Band(0, 0, printed.Power, printed.Toughness);
            Check(expected);
        }

        using var seatsForEachKeyword = TestGame.AtLeastSeats(seats);
        foreach (var band in new[] { lower, upper })
        {
            bool Prints(string keyword) => band.Keywords.Contains(keyword, StringComparer.OrdinalIgnoreCase);
            var subject = new CombatKeywordLinesInAGameTests.CombatSubject(
                name, Variant.Plain, Prints, CanBlock: true, Level: band.Min);
            foreach (var keyword in band.Keywords.Where(keyword => keyword is not ("Unblockable" or "Islandwalk" or "Shroud")))
                await CombatKeywordLinesInAGameTests.Plays(subject, keyword.ToLowerInvariant());
        }

        if (upper.Keywords.Contains("Shroud"))
        {
            source.Counters.Add(CounterType.Level, upper.Min - lower.Max);
            game.SetTurn(game.Bob);
            var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
            IReadOnlyList<object>? offered = null;
            game.Script(game.Bob).OtherTargets = request =>
            {
                offered = request.LegalCandidates;
                return [flier];
            };
            game.AddMana(game.Bob, "R");
            (await game.CastAsync(game.Bob, bolt)).Should().BeTrue();
            offered.Should().Contain(flier).And.NotContain(source, "shroud forbids the upper-band creature as a target");
            await game.ResolveAsync();
        }

        void Check(Band band)
        {
            (source.Power, source.Toughness).Should().Be((band.Power + 1, band.Toughness + 1));
            game.Services.Effects.Compute(source).Keywords.Where(keyword => keyword != "Level up")
                .Should().BeEquivalentTo(band.Keywords);
            var canBlock = !band.Keywords.Contains("Unblockable") && !band.Keywords.Contains("Islandwalk");
            BlockLegality.CanBlock(flier, source, game.Services.Effects).Should().Be(canBlock);
            BlockLegality.CanBlock(bear, source, game.Services.Effects).Should().Be(canBlock && !band.Keywords.Contains("Flying"));
        }
    }
}
