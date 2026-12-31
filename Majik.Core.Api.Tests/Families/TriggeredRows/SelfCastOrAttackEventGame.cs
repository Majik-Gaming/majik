using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SelfCastOrAttackEventGame : TriggerEventGame
{
    internal override string Id => "self-cast-or-attack";
    internal override IReadOnlyList<string> Heads => [SelfCastOrAttackTriggerFamily.Head];
    internal override string? CannotChangeSource => "CR 110.1: the source can still be a spell.";
    internal override int Halves => 2;
    internal override ZoneType StartsIn(int half) => half == 0 ? ZoneType.Hand : ZoneType.Battlefield;
    internal override ZoneType SourceStartsIn => ZoneType.Hand;

    internal override string? Excludes(TriggerInstructionGame then, string head, string words) =>
        words is ControlledCreatureGroupCountersInstructionGame.ColorlessPlacement
            or ControlledCreatureGroupCountersInstructionGame.Placement
            or ControlledCreatureGroupCountersInstructionGame.Target ? null
            : then.Excludes(this, head, words)
                ?? "CR 110.1, 508.3a: the dual-zone games prove source-independent counter placements.";

    internal override Task CauseHalf(int half, TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
        => half == 0 ? Cause(game, you, source, head, watch) : Attack(game, you, source, watch);

    internal override async Task Cause(TestGame game, Player you, Permanent source, string head, Func<Action<int>> watch)
    {
        game.SetTurn(you);
        var bystander = game.Place(you, "Memnite", ZoneType.Hand);
        Assert.True(await game.CastAsync(you, bystander));
        await game.ResolveAsync();
        source.SetPrintedManaCost("{0}");
        await SelfCastEventGame.Cast(game, you, source);
        var happened = watch();
        await game.ResolveAsync();
        happened(1);
    }

    private static async Task Attack(TestGame game, Player you, Permanent source, Func<Action<int>> watch)
    {
        var defender = game.Players.Last(seat => seat != you);
        var other = Creature(game, you);
        game.Script(you).QueueAttackers(new CombatPlan([new(source, defender), new(other, defender)]));
        Action<int>? happened = null;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            happened = watch();
            return PriorityAction.Pass;
        });
        var checkedInCombat = false;
        game.Script(you).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            happened!(1);
            checkedInCombat = true;
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you);
        Assert.True(checkedInCombat);
    }
}
