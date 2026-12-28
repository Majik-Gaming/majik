using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DoubleCountersSpellGame : BoardSpellGame
{
    internal override string Row => "double-counters";
    internal override string Words => "double the number of each kind of counter on target creature";
    internal override IEnumerable<string> OtherWords =>
        ["double the number of +1/+1 counters on target creature", "double the number of each kind of counter on target artifact"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var target = TriggerEventGame.Creature(game, casters[0]);
        using (game.Game.EnterScope())
        {
            CountersService.Add(target, CounterType.PlusOnePlusOne, 2);
            CountersService.Add(target, CounterType.Charge, 1);
        }
        var all = words.Contains("each kind", StringComparison.Ordinal);
        var multiplier = 1 << casters.Count;
        return new(() => $"{target.Counters.Count(CounterType.PlusOnePlusOne)} {target.Counters.Count(CounterType.Charge)}",
            $"{2 * multiplier} {(all ? multiplier : 1)}")
        {
            Chosen = [target],
        };
    }
}
