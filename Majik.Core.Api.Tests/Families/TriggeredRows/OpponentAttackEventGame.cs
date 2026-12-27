using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class OpponentAttackEventGame : TriggerEventGame
{
    internal override string Id => "opponent-attack";

    internal override bool NamesPlayer(string head) => true;
    internal override IReadOnlyList<string> Heads => [OpponentAttackThresholdInAGameTests.Head];

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        var opponent = game.Players.Last(player => player != you);
        game.SetTurn(opponent, StepStateType.DeclareAttackers);
        await DefendingPlayerDamageInAGameTests.Declare(game, opponent,
            (ReadyCreature(), you), (ReadyCreature(), you));
        await DefendingPlayerDamageInAGameTests.Announce(game, opponent);
        var check = watch();
        await game.ResolveAsync();
        check(1);

        Permanent ReadyCreature()
        {
            var creature = Creature(game, opponent);
            creature.ClearSummoningSickness();
            return creature;
        }
    }
}
