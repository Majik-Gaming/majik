using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WatchedCombatDamageEventGame : TriggerEventGame
{
    internal override string Id => "watched-combat-damage";

    internal override bool NamesPlayer(string head) => true;

    internal override string? NoCombatDamageAmount(string head) =>
        head.StartsWith("Whenever a creature you control deals combat damage to ", StringComparison.Ordinal)
        || head.StartsWith("Whenever a Saproling you control deals combat damage to ", StringComparison.Ordinal)
            ? null : base.NoCombatDamageAmount(head);

    internal override IReadOnlyList<string> Heads =>
    [
        "Whenever an artifact creature you control deals combat damage to a player",
        "Whenever a creature you control deals combat damage to an opponent",
        "Whenever a creature you control with flying deals combat damage to a player",
        "Whenever a Saproling you control deals combat damage to a player",
    ];

    // Two creatures the words name hit one player: one firing for each (CR 510.2, 603.2c). A third, which the words
    // of a narrower head do not name, gives none.
    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var narrow = !head.Contains("a creature you control deals", StringComparison.Ordinal);
        var first = CombatDamageHits.Attacker(game, you, head);
        var second = CombatDamageHits.Attacker(game, you, head);
        Permanent[] attackers = narrow ? [first, second, CombatDamageHits.Attacker(game, you, "")] : [first, second];
        return CombatDamageHits.Attack(game, you, attackers, 2, watch);
    }
}
