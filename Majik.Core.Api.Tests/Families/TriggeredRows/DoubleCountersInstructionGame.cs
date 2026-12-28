using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DoubleCountersInstructionGame : TriggerInstructionGame
{
    private const string Group = "double the number of +1/+1 counters on each creature you control";
    private const string EveryTarget = "double the number of each kind of counter on any number of target permanents";
    private const string SingleKind = "double the number of +1/+1 counters on target creature you control";

    internal override string Id => "double-counters";
    internal override IReadOnlyList<string> Words => [DoubleCountersInAGameTests.Instruction, Group, EveryTarget, SingleKind];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var mine = TriggerEventGame.Creature(game, you);
        var foe = TriggerEventGame.Creature(game, Opponents(game, you)[0]);
        using (game.Game.EnterScope())
        {
            CountersService.Add(mine, CounterType.PlusOnePlusOne, 1);
            CountersService.Add(mine, CounterType.Charge, 2);
            CountersService.Add(foe, CounterType.PlusOnePlusOne, 1);
            CountersService.Add(foe, CounterType.Charge, 2);
        }

        if (words != Group)
            game.Script(you).OtherTargets = request =>
            {
                Assert.Contains(mine, request.LegalCandidates);
                if (words == EveryTarget && request.LegalCandidates.Contains(foe)) return [mine, foe];
                if (words != EveryTarget) Assert.DoesNotContain(foe, request.LegalCandidates);
                return [mine];
            };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var witnesses = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView)
            .OfType<Permanent>()
            .Where(permanent => permanent.Counters.Count(CounterType.Charge) == 2)
            .ToArray();
        return times =>
        {
            foreach (var permanent in witnesses)
            {
                if (!permanent.IsPresentOnBattlefield) continue;
                var selected = words == EveryTarget || permanent.Controller == you;
                var multiplier = selected ? 1 << times : 1;
                Assert.Equal(multiplier, permanent.Counters.Count(CounterType.PlusOnePlusOne));
                Assert.Equal(words is Group or SingleKind ? 2 : 2 * multiplier,
                    permanent.Counters.Count(CounterType.Charge));
            }
        };
    }
}
