using FluentAssertions;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.Mana;

/// <summary>
/// CR 601.2h — <see cref="ManaUnitSelection.TreasureSpendVaries"/> agrees with
/// trying every set of units that pays.
/// </summary>
public sealed class TreasureSpendVariesTests
{
    private static readonly ManaColor[] Colors = [ManaColor.White, ManaColor.Green, ManaColor.Colorless];

    [Theory]
    [InlineData("1")]
    [InlineData("G")]
    [InlineData("1G")]
    [InlineData("GG")]
    [InlineData("WG")]
    [InlineData("2")]
    [InlineData("C1")]
    [InlineData("S")]
    [InlineData("S1G")]
    [InlineData("{2/W}")]
    [InlineData("{G/W}{2/G}")]
    public void AgreesWithEveryPayingSetOfUnits(string written)
    {
        var cost = ManaCost.Parse(written);
        var kinds = (from color in Colors
                     from snow in new[] { false, true }
                     from treasure in new[] { false, true }
                     select (color, snow, treasure)).ToArray();
        var random = new System.Random(5);
        for (var trial = 0; trial < 3000; trial++)
        {
            var units = Enumerable.Range(0, random.Next(0, 7)).Select(_ =>
            {
                var (color, snow, treasure) = kinds[random.Next(kinds.Length)];
                return new ManaUnit(color, default, null, null, ManaDuration.Step) { Snow = snow, Treasure = treasure };
            }).ToArray();

            var spent = new HashSet<int>();
            for (var set = 0; set < 1 << units.Length; set++)
            {
                var chosen = units.Where((_, i) => (set & (1 << i)) != 0).ToArray();
                var counts = ManaPool.CountOf(chosen);
                if (cost.HybridResolutions().Any(plain => plain.TotalValue == chosen.Length && counts.CanPay(plain)))
                    spent.Add(chosen.Count(unit => unit.Treasure));
            }

            var pool = units.Aggregate(ManaPool.Empty, (held, unit) => held.Add([unit]));
            ManaUnitSelection.TreasureSpendVaries(pool, cost, ManaSpendContext.None).Should()
                .Be(spent.Count > 1, "pool {0}", string.Join(", ", units.Select(u => $"{u.Color}{(u.Snow ? " snow" : "")}{(u.Treasure ? " treasure" : "")}")));
        }
    }
}
