using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class WatchedCombatDamageEventGame : TriggerEventGame
{
    internal const string HitsYou = "Whenever a creature deals combat damage to you";

    internal const string AnyCreature = "Whenever a creature deals combat damage to one of your opponents";
    internal const string EnchantedPlayer = "Whenever a creature deals combat damage to enchanted player";
    internal const string Abomination = "Whenever a Gamma or Villain you control deals combat damage to a player";
    internal const string AnySliver = "Whenever a Sliver deals combat damage to a player";

    internal override string Id => "watched-combat-damage";

    // CR 109.5, 608.2c: "you" is already the controller, so a hit on you introduces only the creature.
    internal override bool NamesPlayer(string head) =>
        head != HitsYou && !head.EndsWith("a player or battle", StringComparison.Ordinal);

    internal override string? NoCombatDamageAmount(string head) => null;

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
        || head is AnyCreature or AnySliver or EnchantedPlayer or Abomination or "Whenever a Goblin deals combat damage to a player"
        || head is "Whenever a Dwarf you control deals combat damage to a player or battle"
            or "Whenever a Goblin or Orc you control deals combat damage to a player"
            or "Whenever a creature with skulk deals combat damage to one of your opponents"
        || head.StartsWith("Whenever this creature or another ", StringComparison.Ordinal)
        || SupportedQualifier(head)
        || head.StartsWith("Whenever a ", StringComparison.Ordinal)
            && head.IndexOf(" you control deals combat damage to ", StringComparison.Ordinal) is > 11 and var end
            && Enum.TryParse<Majik.Core.Cards.Types.CardSubtype>(head.AsSpan(11, end - 11), out _);

    private static bool SupportedQualifier(string head) =>
        head.Contains(" deals combat damage to ", StringComparison.Ordinal)
        && head.Contains(" you control", StringComparison.Ordinal)
        && new[] { "with deathtouch", "with a +1/+1 counter on it", "with a counter on it",
            "enchanted creature", "modified creature", "with toxic", "nontoken artifact creature" }
            .Any(word => head.Contains(word, StringComparison.Ordinal));

    // Two creatures the words name hit one player: one firing for each (CR 510.2, 603.2c). A third, which the words
    // of a narrower head do not name, gives none.
    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var toYou = head == HitsYou;
        var attacker = toYou ? game.Players.Last(seat => seat != you) : you;
        var fixtures = WatchedCreatureFixtures.For(head);
        if (Heads.Contains(head, StringComparer.Ordinal))
        {
            var firstRaider = CombatDamageHits.Attacker(game, attacker, head, toYou ? 1 : 2);
            var secondRaider = CombatDamageHits.Attacker(game, attacker, head, toYou ? 1 : 3);
            var narrow = !toYou && !head.Contains("a creature you control deals", StringComparison.Ordinal);
            Permanent[] raiders = narrow ? [firstRaider, secondRaider, CombatDamageHits.Attacker(game, you, "")] : [firstRaider, secondRaider];
            if (!toYou)
            {
                // Noncombat damage from a matching creature leaves this combat trigger silent.
                var foe = game.Players.Last(seat => seat != you);
                Majik.Core.Effects.DamageFunnel.Deal(foe, 1, firstRaider);
                Assert.DoesNotContain(game.Services.Triggers.WaitingOrDelayed, firing => firing.Source == source);
            }
            await Hit(raiders);
            return;
        }
        var body = fixtures[0].Body;
        var first = head.StartsWith("Whenever this creature or another ", StringComparison.Ordinal) ? source
            : Place(body with { Power = toYou ? 1 : 2, Type = head == Abomination ? CardSubtype.Gamma : body.Type });
        first.ClearSummoningSickness();
        var secondType = head == Abomination ? CardSubtype.Villain
            : head.Contains("Goblin or Orc", StringComparison.Ordinal) ? CardSubtype.Orc : body.Type;
        var second = Place(body with { Power = toYou ? 1 : 3, Type = secondType });
        var attackers = new List<Permanent> { first, second };
        if (head == Abomination)
            attackers.Add(CombatDamageHits.Attacker(game, attacker, ""));
        foreach (var (creature, fits) in fixtures.Skip(1))
            if (!fits) attackers.Add(Place(creature));
        Permanent Place(WatchedCreatureFixtures.Creature creature)
        {
            var placed = creature.Place(game, attacker);
            placed.ClearSummoningSickness();
            return placed;
        }
        await Hit([.. attackers]);

        async Task Hit(Permanent[] raiders)
        {
            if (!toYou)
            {
                var defender = head.EndsWith("a player or battle", StringComparison.Ordinal)
                    ? await CombatDamageHits.Battle(game, attacker) : null;
                if (head == EnchantedPlayer && source.Enchanted is not Player)
                    source.AttachAura(InstructionGame.Opponent(game, you));
                await CombatDamageHits.Attack(game, attacker, raiders, 2, watch, defender);
                return;
            }

            var lifeBeforeCombat = you.LifeTotal;
            await CombatDamageHits.Attack(game, attacker, raiders, 2, () =>
            {
                // CR 510.2–3: watch the instruction from the board after both hits and before either firing resolves.
                Assert.Equal(lifeBeforeCombat - 2, you.LifeTotal);
                return watch();
            }, defender: you);
        }
    }
}
