using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CountedAttackPumpThreeSeatTests
{
    private const string Korok = "Korok, Liberated Rage";

    [Fact]
    [ThreeSeatProof(Korok, 1, OpponentWordings.AnOpponent)]
    public async Task AttackingBothOpponentsPumpsTheEntireGroupByTwo()
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        using var table = new TestGame(seat, seat, seat);
        var you = table.Alice;
        var korok = (Permanent)table.Place(you, Korok);
        var attacker = (Permanent)table.Place(you, "Grizzly Bears");
        var resting = (Permanent)table.Place(you, "Grizzly Bears");
        korok.ClearSummoningSickness();
        attacker.ClearSummoningSickness();
        var script = table.Script(you);
        script.QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(korok, table.Bob), new AttackerDeclaration(attacker, table.Carol)]));
        var after = (Power: 0, Toughness: 0);
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            after = (resting.GetEffectivePower(), resting.GetEffectiveToughness());
            return PriorityAction.Pass;
        });

        await table.RunTurnAsync(you);

        Assert.Equal((4, 4), after);
        Assert.Equal((2, 2), (resting.GetEffectivePower(), resting.GetEffectiveToughness()));
    }
}
