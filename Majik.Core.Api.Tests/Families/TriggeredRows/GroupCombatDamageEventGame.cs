using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Counters;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GroupCombatDamageEventGame : TriggerEventGame
{
    internal override string Id => "group-combat-damage";

    internal override bool NamesPlayer(string head) => true;

    internal override IReadOnlyList<string> Heads =>
    [
        "Whenever one or more artifact creatures you control deal combat damage to a player",
        "Whenever one or more creatures you control deal combat damage to an opponent",
    ];

    internal override bool PlaysPrintedHead(string head) => base.PlaysPrintedHead(head)
        || head is "Whenever one or more creatures you control with +1/+1 counters on them deal combat damage to a player"
            or "Whenever one or more creatures you control that entered this turn deal combat damage to a player"
            or "Whenever one or more colorless creatures you control deal combat damage to a player"
            or "Whenever one or more Ninjas and/or Rogues you control deal combat damage to a player"
            or "Whenever one or more Ninja or Rogue creatures you control deal combat damage to a player";

    // Two creatures the words name hit one player at one time: one firing (CR 510.2, 603.2c).
    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var pair = head.Contains("Ninja", StringComparison.Ordinal);
        var first = pair ? new WatchedCreatureFixtures.Creature(Type: CardSubtype.Ninja).Place(game, you)
            : CombatDamageHits.Attacker(game, you, head);
        var second = pair ? new WatchedCreatureFixtures.Creature(Type: CardSubtype.Rogue).Place(game, you)
            : CombatDamageHits.Attacker(game, you, head);
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        if (head.Contains("counters on them", StringComparison.Ordinal))
        {
            first.Counters.Add(CounterType.PlusOnePlusOne, 1);
            second.Counters.Add(CounterType.PlusOnePlusOne, 1);
        }
        if (head.Contains("entered this turn", StringComparison.Ordinal))
        {
            game.Leave(first, ZoneType.Hand);
            game.Leave(second, ZoneType.Hand);
            game.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
            {
                foreach (var attacker in new[] { first, second })
                {
                    game.Services.Zones.MoveCard(attacker, ZoneType.Hand, ZoneType.Battlefield, you);
                    attacker.ClearSummoningSickness();
                    // CR 508.1a: Thalia can make this same-turn entrant start tapped.
                    if (attacker.IsTapped) attacker.Untap();
                }
                return Majik.Core.Players.Agents.PriorityAction.Pass;
            });
        }
        return CombatDamageHits.Attack(game, you, [first, second], 1, watch);
    }
}
