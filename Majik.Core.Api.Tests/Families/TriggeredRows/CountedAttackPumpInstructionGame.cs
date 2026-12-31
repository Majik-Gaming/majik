using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CountedAttackPumpInstructionGame : TriggerInstructionGame
{
    internal override string Id => CountedAttackPumpRow.Name;

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is SelfAttackEventGame or ObjectAttackEventGame or AttachedAttackEventGame ? null : "CR 508.3a, 508.6: the proof uses the source creature's own attack to count opponents attacked this turn.";

    internal override IReadOnlyList<string> Words =>
    [
        "creatures you control" + CountedAttackPumpInAGameTests.Pump,
        "other creatures you control" + CountedAttackPumpInAGameTests.Pump,
        "attacking creatures you control" + CountedAttackPumpInAGameTests.Pump,
        "other attacking creatures" + CountedAttackPumpInAGameTests.Pump,
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        TurnChangeWords.Put(game, you);
        TurnChangeWords.Put(game, Opponents(game, you)[0]);
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words) =>
        Watch(game, you, source, words, at is not ObjectAttackEventGame || head == ObjectAttackEventGame.Yours);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        Watch(game, you, source, words, attacked: true);

    private static Action<int> Watch(TestGame game, Player you, Permanent source, string words, bool attacked)
    {
        var group = words[..^CountedAttackPumpInAGameTests.Pump.Length];
        var attacking = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.Creatures())
            .Where(creature => creature.IsAttacking()).ToArray();
        var opponentsAttacked = attacking.Where(creature => creature.Controller == you)
            .Select(creature => CombatStatus.Of(creature)?.DefendingPlayerOf(creature))
            .Where(player => player is not null && player != you).Distinct().Count();
        var checks = game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.Creatures())
            .Select(card => (Check: new TurnChangeWords(1, 1, []).Watch(card),
                Included: TriggeredLineGames.Picks(group, card, source, you, attacking))).ToArray();
        if (attacked) Assert.Contains(checks, card => card.Included);
        Assert.Contains(checks, card => !card.Included);
        return times =>
        {
            foreach (var (check, included) in checks) check(included && attacked ? times * opponentsAttacked : 0);
        };
    }
}
