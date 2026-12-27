using FluentAssertions;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.Mana;

/// <summary>
/// CR 601.2h — <see cref="ManaUnitSelection.TreasureSpendVaries"/> and
/// <see cref="ManaUnitSelection.TurnManaSpendVaries"/> agree with trying every
/// set of units that pays.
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
        AgreesWithEverySet(written, unit => unit with { Treasure = true }, unit => unit.Treasure, ManaUnitSelection.TreasureSpendVaries);
        AgreesWithEverySet(written, unit => unit with { Lasts = ManaDuration.Turn }, unit => unit.Lasts == ManaDuration.Turn,
            ManaUnitSelection.TurnManaSpendVaries);
    }

    private static void AgreesWithEverySet(string written, Func<ManaUnit, ManaUnit> mark, Func<ManaUnit, bool> marked,
        Func<ManaPool, ManaCost, ManaSpendContext, bool> varies)
    {
        var cost = ManaCost.Parse(written);
        var kinds = (from color in Colors
                     from snow in new[] { false, true }
                     from special in new[] { false, true }
                     select (color, snow, special)).ToArray();
        var random = new System.Random(5);
        for (var trial = 0; trial < 3000; trial++)
        {
            var units = Enumerable.Range(0, random.Next(0, 7)).Select(_ =>
            {
                var (color, snow, special) = kinds[random.Next(kinds.Length)];
                var unit = new ManaUnit(color, default, null, null, ManaDuration.Step) { Snow = snow };
                return special ? mark(unit) : unit;
            }).ToArray();

            var spent = new HashSet<int>();
            for (var set = 0; set < 1 << units.Length; set++)
            {
                var chosen = units.Where((_, i) => (set & (1 << i)) != 0).ToArray();
                var counts = ManaPool.CountOf(chosen);
                if (cost.HybridResolutions().Any(plain => plain.TotalValue == chosen.Length && counts.CanPay(plain)))
                    spent.Add(chosen.Count(marked));
            }

            var pool = units.Aggregate(ManaPool.Empty, (held, unit) => held.Add([unit]));
            varies(pool, cost, ManaSpendContext.None).Should()
                .Be(spent.Count > 1, "pool {0}", string.Join(", ", units.Select(u => $"{u.Color}{(u.Snow ? " snow" : "")}{(marked(u) ? " marked" : "")}")));
        }
    }
}
