using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MyriadDiscardInAGameTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Banshee of the Dread Choir", 2)]
    [InlineData("Banshee of the Dread Choir", 4)]
    public async Task EachMyriadCopyMakesItsOwnDefenderDiscard(string card, int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var attacker = (Creature)await ScenarioKit.Cast(game, you, card, "3BB");
        await game.ResolveAsync();
        attacker.ClearSummoningSickness();
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        foreach (var opponent in game.Players.Skip(1))
            game.Place(opponent, "Forest", ZoneType.Hand);
        for (var i = 2; i < seats; i++) script.QueueYesNo(true);

        var discards = game.Record<DiscardedEvent>();
        var moves = game.Record<CardMovedEvent>();
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            var combat = game.Game.Combat!;
            var copies = combat.AttackingCreatures().Where(creature => creature.IsToken && creature.Name == card).ToArray();
            Assert.Equal(seats - 2, copies.Length);
            Assert.All(copies, creature =>
                Assert.True(creature.IsTapped && combat.AttackOf(creature) is { Declared: false }));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        // CR 702.116a, 707.2: the tokens copy the discard trigger and are exiled at end of combat.
        foreach (var opponent in game.Players.Skip(1))
        {
            Assert.Equal(16, opponent.LifeTotal);
            Assert.Single(discards, discard => discard.Player == opponent);
        }
        Assert.DoesNotContain(discards, discard => discard.Player == you);
        Assert.Equal(seats - 2, moves.Count(move => move.ToZone == ZoneType.Exile
            && move.Card is Permanent { IsToken: true } && move.Card.Name == card));
        Assert.True(attacker.IsPresentOnBattlefield);
    }
}
