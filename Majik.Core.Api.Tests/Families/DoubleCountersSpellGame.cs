using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DoubleCountersSpellGame : BoardSpellGame
{
    internal override string Row => "double-counters";
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words => "double the number of each kind of counter on target creature";
    internal override IEnumerable<string> OtherWords =>
        [
            "double the number of +1/+1 counters on target creature",
            "double the number of each kind of counter on target artifact",
            "put a +1/+1 counter on target creature you control, then double the number of each kind of counter on that creature",
        ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var target = TriggerEventGame.Creature(game, casters[0]);
        using (game.Game.EnterScope())
        {
            CountersService.Add(target, CounterType.PlusOnePlusOne, 2);
            CountersService.Add(target, CounterType.Charge, 1);
        }
        var all = words.Contains("each kind", StringComparison.Ordinal);
        var resolutions = words.Contains("you control", StringComparison.Ordinal)
            ? casters.Count(caster => caster == target.Controller) : casters.Count;
        var multiplier = 1 << resolutions;
        var placedFirst = words.StartsWith("put ", StringComparison.Ordinal);
        var size = placedFirst ? 4 * multiplier - 2 : 2 * multiplier;
        return new(() => $"{target.Counters.Count(CounterType.PlusOnePlusOne)} {target.Counters.Count(CounterType.Charge)}",
            $"{size} {(all ? multiplier : 1)}")
        {
            Chosen = [target],
        };
    }
}
