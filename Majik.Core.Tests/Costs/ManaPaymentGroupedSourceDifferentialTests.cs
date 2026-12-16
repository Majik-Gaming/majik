using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// #6467 — on seeded boards with repeated sources, small enough for the search
/// over every source, the grouped search gives the same verdict and the same
/// activations, and its plan pays when carried out (CR 601.2g-h). Payments of
/// an automatic choice, of named sources that must all be used, and the
/// prompt's list, which asks for one payment through a required source.
/// </summary>
public sealed class ManaPaymentGroupedSourceDifferentialTests(ITestOutputHelper output)
{
    private static readonly string[] Feeders =
        ["Wastes", "Island", "Forest", "Mountain", "Snow-Covered Island", "Delighted Halfling", "Mana Confluence", "Underground River"];

    private static readonly string[] Filters =
    [
        "Darkwater Catacombs", "Mossfire Valley", "Skycloud Expanse", "Dimir Signet", "Izzet Signet", "Mana Prism",
        "Fire-Lit Thicket", "Sunken Ruins", "Prismatic Lens",
    ];

    private static readonly string[] Costs =
    [
        "{2}", "{4}", "{6}", "{U}{U}", "{U}{U}{U}", "{1}{U}{B}", "{B}{B}{B}{B}", "{C}{U}{U}", "{C}{C}{U}", "{R}{R}{G}{G}",
        "{2}{U}{B}", "{3}{R}{G}", "{U/R}{U}{U}", "{2}{U/B}{U/B}", "{U/P}{U}{B}", "{W}{U}{B}", "{5}{U}", "{4}{B}{B}",
    ];

    private enum Mode { Automatic, NamedAllUsed, ListWitness }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task OnSeededSmallBoards_TheGroupedSearch_AgreesWithTheSearchOverEverySource(int modeNumber)
    {
        var mode = (Mode)modeNumber;
        var random = new System.Random(6467 + modeNumber);
        var disagreements = new List<string>();
        var paid = 0;
        var cheaper = 0;

        for (var board = 0; board < 250; board++)
        {
            var names = Board(random);
            var costText = Costs[random.Next(Costs.Length)];
            var floating = random.Next(3) == 0 ? new[] { "U", "B", "C", "R", "UB" }[random.Next(5)] : "";

            using var game = new TestGame(new(Life: random.Next(2, 6)));
            var alice = game.Alice;
            var sources = names.Select(name => (ICard)game.Place(alice, name)).ToList();
            if (floating.Length > 0) game.AddMana(alice, floating);

            var cost = ManaCost.Parse(costText);
            var splits = cost.PhyrexianPips.Count == 0 ? [Array.Empty<ManaColor>()] : cost.PhyrexianSplits().ToArray();
            var split = splits[random.Next(splits.Length)];
            var plain = cost.PayPhyrexian(split);

            using var scope = game.Game.EnterScope();
            var options = sources.Select(card => (IReadOnlyList<IManaAbility>)Payment.AbilitiesOf(card, game.Services.Effects)
                    .Where(a => ManaPaymentResolver.CouldActivateInSequence(a, alice))
                    .SelectMany(a => ProjectedManaAbility.For(a, null, includeFeeders: true, demand: plain.MaximumManaPayment))
                    .ToList())
                .Where(group => group.Count > 0).ToList();
            if (options.Count == 0) continue;
            var required = mode == Mode.ListWitness ? random.Next(options.Count) : -1;

            List<IManaAbility>? Search() => ManaPaymentResolver.FindPayment(alice.ManaPool, options, plain, null,
                everySource: mode == Mode.NamedAllUsed, required: required, manual: mode != Mode.Automatic,
                reservedLife: 2 * split.Count);

            List<IManaAbility>? expected;
            using (ManaPaymentResolver.WithoutPlainPhase())
            using (ManaPaymentResolver.WithoutGrouping())
                expected = Search();
            List<IManaAbility>? ungrouped;
            using (ManaPaymentResolver.WithoutGrouping()) ungrouped = Search();
            ManaPaymentResolver.ResetSearchStates();
            var actual = Search();
            if (ManaPaymentResolver.OrderedSearchStatesTotal > 0) cheaper++;

            var label = $"board {board} {mode}: {costText} floating '{floating}' required {required} [{string.Join(", ", names)}]";
            if ((expected is null) != (actual is null))
            {
                disagreements.Add($"{label}: before {(expected is null ? "no" : "yes")}, now {(actual is null ? "no" : "yes")}");
                continue;
            }
            if (actual is null) continue;
            paid++;

            static IEnumerable<string> Told(IEnumerable<IManaAbility> steps) => steps.Select(step =>
                $"{((Card)step.Source).Name}#{((Card)step.Source).InstanceId} {string.Concat(ProjectedManaAbility.UnitsOf(step).Select(u => u.Color))}");
            if (!Told(actual).SequenceEqual(Told(ungrouped!)))
                disagreements.Add($"{label}: before {string.Join("; ", Told(ungrouped!))}, now {string.Join("; ", Told(actual))}");

            var resolver = new ManaPaymentResolver(game.Services.Effects);
            foreach (var step in actual)
            {
                if (await resolver.TryProduceAsync(step, alice, null, default, () => { }) is null)
                    disagreements.Add($"{label}: {((ICard)step.Source).Name} refused to activate");
            }
            if (!alice.ManaPool.CanPay(plain)) disagreements.Add($"{label}: the plan does not pay");
        }

        output.WriteLine($"{mode}: {paid} of 250 boards paid, {cheaper} searched in order");
        disagreements.Should().BeEmpty();
        paid.Should().BeInRange(25, 225, "the seeds cover both verdicts");
        cheaper.Should().BeGreaterThan(50);
    }

    /// <summary>One or two feeders, and up to six priced sources of one or two
    /// names, so most boards repeat one.</summary>
    private static List<string> Board(System.Random random)
    {
        var names = new List<string>();
        var feeders = random.Next(0, 3);
        for (var i = 0; i < feeders; i++) names.Add(Feeders[random.Next(Feeders.Length)]);
        var kinds = random.Next(1, 3);
        for (var kind = 0; kind < kinds; kind++)
        {
            var name = Filters[random.Next(Filters.Length)];
            for (var i = random.Next(1, kinds == 1 ? 6 : 4); i > 0; i--) names.Add(name);
        }
        return names.OrderBy(_ => random.Next()).ToList();
    }
}
