using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TimedTopPlayInstructionGame : TriggerInstructionGame
{
    internal const string Example = "exile the top two cards of your library. Until the end of your next turn, you may play those cards";

    internal override string Id => "exile-top-choose-play";
    internal override IReadOnlyList<string> Words => [Example];
    internal override bool IsControllerOnlyInstruction(string words) => true;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        LookAndTakeEffectGame.Stock(game, you, ["Forest", "Memnite"]);
        new TimedTopPlayObserver(game, you, words).Queue();
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        new TimedTopPlayObserver(game, you, words).Watch();

    // CR 510.2, 514.2: observe all strikes before cleanup removes their permissions.
    internal static async Task AfterCombatHits(TestGame game, Player you, Permanent source, Func<Action<int>> watch,
        bool sourceLeaves)
    {
        var other = CombatDamageHits.Attacker(game, you, "");
        source.ClearSummoningSickness();
        var foe = game.Players.Last(seat => seat != you);
        var strikes = CombatAbilities.HasDoubleStrike(source) ? 2 : 1;
        game.Script(you).QueueAttackers(new CombatPlan([new(source, foe), new(other, foe)]));
        var check = watch();
        if (sourceLeaves)
            game.Script(you).QueuePriorityAt(StepStateType.CombatDamage, _ =>
            {
                game.Leave(source, ZoneType.Exile);
                return PriorityAction.Pass;
            });
        var checkedGrants = false;
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            check(strikes);
            checkedGrants = true;
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.True(checkedGrants, "the game reaches the second main phase before cleanup");
    }

    internal static async Task AfterAttacking(TestGame game, Player you, Permanent source, Func<Action<int>> watch,
        Func<Permanent>? enter)
    {
        new AttackedWithConditionGame().Set(game, you, AttackedWithConditionGame.Attacked, met: true);
        Action<int>? check = null;
        game.Script(you).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            if (enter is null)
                game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, you);
            else
                enter();
            check = watch();
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.NotNull(check);
        check(1);
    }
}
