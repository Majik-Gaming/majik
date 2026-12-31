using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WatchedCombatDamageEventGame : TriggerEventGame
{
    internal const string HitsYou = "Whenever a creature deals combat damage to you";

    internal override string Id => "watched-combat-damage";

    // CR 109.5, 608.2c: "you" is already the controller, so a hit on you introduces only the creature.
    internal override bool NamesPlayer(string head) => head != HitsYou;

    internal override string? NoCombatDamageAmount(string head) =>
        head == HitsYou
        || head.StartsWith("Whenever an artifact creature you control deals combat damage to ", StringComparison.Ordinal)
        || head.StartsWith("Whenever a creature you control deals combat damage to ", StringComparison.Ordinal)
        || head.StartsWith("Whenever a creature you control with flying deals combat damage to ", StringComparison.Ordinal)
        || head.StartsWith("Whenever a Saproling you control deals combat damage to ", StringComparison.Ordinal)
            ? null : base.NoCombatDamageAmount(head);

    internal override IReadOnlyList<string> Heads =>
    [
        "Whenever an artifact creature you control deals combat damage to a player",
        "Whenever a creature you control deals combat damage to a player",
        "Whenever a creature you control deals combat damage to an opponent",
        HitsYou,
        "Whenever a creature you control with flying deals combat damage to a player",
        "Whenever a Saproling you control deals combat damage to a player",
    ];

    internal override bool PlaysPrintedHead(string head) => base.PlaysPrintedHead(head)
        || head.StartsWith("Whenever a creature you control with deathtouch deals combat damage to ", StringComparison.Ordinal)
        || head.StartsWith("Whenever a ", StringComparison.Ordinal)
            && head.IndexOf(" you control deals combat damage to ", StringComparison.Ordinal) is > 11 and var end
            && Enum.TryParse<Majik.Core.Cards.Types.CardSubtype>(head.AsSpan(11, end - 11), out _);

    // Two creatures the words name hit one player: one firing for each (CR 510.2, 603.2c). A third, which the words
    // of a narrower head do not name, gives none.
    internal override Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var toYou = head == HitsYou;
        var attacker = toYou ? game.Players.Last(seat => seat != you) : you;
        var narrow = !toYou && !head.Contains("a creature you control deals", StringComparison.Ordinal);
        var first = CombatDamageHits.Attacker(game, attacker, head, toYou ? 1 : 2);
        var second = CombatDamageHits.Attacker(game, attacker, head, toYou ? 1 : 3);
        Permanent[] attackers = narrow ? [first, second, CombatDamageHits.Attacker(game, you, "")] : [first, second];
        if (!toYou)
        {
            // A noncombat hit from a matching creature distinguishes the printed combat qualification.
            var foe = game.Players.Last(seat => seat != you);
            Majik.Core.Effects.DamageFunnel.Deal(foe, 1, first);
            Assert.DoesNotContain(game.Services.Triggers.WaitingOrDelayed, firing => firing.Source == source);
            return CombatDamageHits.Attack(game, attacker, attackers, 2, watch);
        }

        var lifeBeforeCombat = you.LifeTotal;
        return CombatDamageHits.Attack(game, attacker, attackers, 2, () =>
        {
            // CR 510.2–3: watch the instruction from the board after both hits and before either firing resolves.
            Assert.Equal(lifeBeforeCombat - 2, you.LifeTotal);
            return watch();
        }, defender: you);
    }
}
