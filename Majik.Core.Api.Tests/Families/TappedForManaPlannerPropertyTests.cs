using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.TestSupport;
using Xunit;
using ManaColor = Majik.Core.ValueObjects.ManaColor;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The planner against an exhaustive search over random boards (CR 601.2g, 605.4a): it offers a payment for
/// exactly the costs some choice of taps can pay, and what it offers pays.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TappedForManaPlannerPropertyTests
{
    private static readonly (string Name, string[] Outputs)[] Sources =
    [
        ("Wastes", ["C"]), ("Forest", ["G"]), ("Swamp", ["B"]), ("Overgrown Tomb", ["B", "G"]),
        ("Adarkar Wastes", ["C", "W", "U"]), ("Llanowar Elves", ["G"]),
    ];

    private static readonly string[] Bonuses =
        ["Forsaken Monument", "Mirari's Wake", "Nirkana Revenant", "Vernal Bloom", "Mana Flare", "Zhur-Taa Ancient"];

    private static readonly string[] Costs =
        ["{1}", "{2}", "{3}", "{4}", "{5}", "{6}", "{C}{C}", "{1}{C}", "{G}{G}", "{B}{B}", "{G}{G}{G}", "{2}{B}{B}",
            "{C}{C}{C}", "{3}{G}{G}", "{W}{U}", "{8}"];

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task OffersExactlyWhatSomeTapsCanPay(int seed)
    {
        var random = new System.Random(seed);
        for (var sample = 0; sample < 12; sample++)
        {
            var board = Enumerable.Range(0, random.Next(1, 7)).Select(_ => random.Next(Sources.Length)).ToArray();
            var bonuses = Enumerable.Range(0, random.Next(1, 3)).Select(_ => Bonuses[random.Next(Bonuses.Length)]).ToArray();
            var reachable = Reachable(board, bonuses);
            foreach (var cost in Costs)
            {
                using var game = new TestGame();
                game.SetTurn(game.Alice);
                foreach (var bonus in bonuses) game.Place(game.Alice, bonus);
                foreach (var index in board) game.Place(game.Alice, Sources[index].Name);
                var total = TotalCost.Of([new ManaCostCost(cost)], game.Alice, ManaSpendContext.None);
                var context = new PaymentContext(game.Alice, game.Services.Effects, game.Services.EventBus);
                var expected = reachable.Any(pool => Pays(pool, cost));
                var plan = Payment.Propose(total, context);
                var where = $"seed {seed}, sample {sample}, {cost}, {string.Join('+', board.Select(i => Sources[i].Name))} with {string.Join('+', bonuses)}";
                (plan is not null).Should().Be(expected, where);
                if (plan is not null)
                    (await Payment.ExecuteAsync(total, plan, context, game.Context())).Paid.Should().BeTrue(where);
            }
        }
    }

    // Every pool some choice of taps makes, worked from the printed lines rather than from the engine.
    private static List<string> Reachable(int[] board, string[] bonuses)
    {
        List<string> pools = [""];
        foreach (var index in board)
        {
            var (name, outputs) = Sources[index];
            var next = new List<string>(pools);
            foreach (var made in outputs)
                foreach (var pool in pools)
                    next.Add(pool + made + string.Concat(bonuses.Select(bonus => Added(bonus, name, made))));
            pools = [.. next.Distinct()];
        }
        return pools;
    }

    private static string Added(string bonus, string source, string made)
    {
        var land = source != "Llanowar Elves";
        return bonus switch
        {
            "Forsaken Monument" => made == "C" ? "C" : "",
            "Mirari's Wake" or "Mana Flare" or "Zhur-Taa Ancient" => land ? made : "",
            "Nirkana Revenant" => source is "Swamp" or "Overgrown Tomb" ? "B" : "",
            "Vernal Bloom" => source is "Forest" or "Overgrown Tomb" ? "G" : "",
            _ => throw new InvalidOperationException(bonus),
        };
    }

    private static bool Pays(string pool, string cost)
    {
        var left = pool.ToList();
        var generic = 0;
        foreach (var symbol in System.Text.RegularExpressions.Regex.Matches(cost, @"\{(.+?)\}").Select(m => m.Groups[1].Value))
        {
            if (int.TryParse(symbol, out var n)) generic += n;
            else if (!left.Remove(symbol[0])) return false;
        }
        return left.Count >= generic;
    }
}
