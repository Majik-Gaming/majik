using Majik.Core.Cards;
using Majik.Core.Players;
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

    // Two creatures the words name hit one player at one time: one firing (CR 510.2, 603.2c).
    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch) =>
        CombatDamageHits.Attack(game, you,
            [CombatDamageHits.Attacker(game, you, head), CombatDamageHits.Attacker(game, you, head)], 1, watch);
}
