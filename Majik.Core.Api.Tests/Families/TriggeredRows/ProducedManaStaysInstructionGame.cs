using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ProducedManaStaysInstructionGame : TriggerInstructionGame
{
    internal const string Retention = ". Until end of turn, you don't lose this mana as steps and phases end";
    internal const string Chosen = "add one mana of any color" + Retention;
    internal const string Red = "add {R}" + Retention;
    internal const string RedAndGreen = "add {R}{R}{R}{G}{G}{G}" + Retention;

    internal override string Id => "produced-mana-stays";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is SelfAttackEventGame or ObjectAttackEventGame or AttachedAttackEventGame ? null : "CR 106.4, 508.3a: this product proves the retained mana on the source creature's own attack.";
    internal override IReadOnlyList<string> Words => [Chosen, Red, RedAndGreen];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        ArrangeChoice(game, you, words);

    internal static void ArrangeChoice(TestGame game, Player you, string words)
    {
        if (words != Chosen) return;
        for (var i = 0; i < 2; i++) game.Script(you).QueueChoice(_ => [ManaColor.Green]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = game.Players.ToDictionary(seat => seat, seat => seat.ManaPool.Units);
        return times =>
        {
            foreach (var seat in game.Players)
            {
                Assert.Equal(before[seat], seat.ManaPool.Units.Take(before[seat].Length));
                CheckAdded(seat.ManaPool.Units.Skip(before[seat].Length), words, seat == you ? times : 0);
            }
        };
    }

    internal static void CheckAdded(IEnumerable<ManaUnit> units, string words, int times)
    {
        var added = units.ToArray();
        var output = words == Chosen ? ManaCost.OfType(ManaColor.Green, 1) : ManaCost.Parse(words[4..^Retention.Length]);
        var total = Enumerable.Repeat(output, times).Aggregate(ManaCost.Zero, (cost, next) => cost.Combine(next));
        Assert.Equal(ManaCounts.Of(total), ManaPool.CountOf(added));
        Assert.All(added, unit => Assert.Equal(ManaDuration.Turn, unit.Lasts));
    }
}
