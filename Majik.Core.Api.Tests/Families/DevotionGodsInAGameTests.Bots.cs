using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DevotionGodsInAGameTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task BothBotsAttackAndBlockWithHeliodOnlyWhileHeIsACreature(bool client, bool devoted)
    {
        using (var game = Table.New(deck: ScenarioKit.Library, atLeast: 2))
        {
            var heliod = Setup(game, client, devoted);
            var attacks = game.Record<CreatureAttacksEvent>();
            var anthem = game.Alice.Zones.Battlefield.CardsView.First(card => card.Name == "Glorious Anthem");
            if (devoted)
            {
                var removal = game.Place(game.Bob, "Disenchant", ZoneType.Hand);
                game.Place(game.Bob, "Plains");
                game.Place(game.Bob, "Plains");
                var script = game.Script(game.Bob);
                script.QueueTargets([anthem]);
                script.QueuePriorityAt(StepStateType.DeclareAttackers, _ => new PriorityAction.CastSpell(removal, []));
            }

            await game.RunTurnAsync(game.Alice);
            Assert.Equal(devoted, attacks.Any(attack => attack.Attacker == heliod));
            if (devoted)
            {
                Assert.Empty(game.Script(game.Bob).ActionsReversed);
                Assert.Equal(ZoneType.Graveyard, anthem.Zone);
            }
            Assert.False(heliod.IsEffectivelyCreature());
            Assert.Equal(20, game.Bob.LifeTotal);
        }
        using (var game = Table.New(deck: ScenarioKit.Library, atLeast: 4))
        {
            var heliod = Setup(game, client, devoted);
            game.Alice.LifeTotal = 1;
            var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
            game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(bear, game.Alice)]));
            var blocks = game.Record<CreatureBlocksEvent>();
            await game.RunTurnAsync(game.Bob);
            Assert.Equal(devoted, blocks.Any(block => block.Blocker == heliod && block.BlockedAttacker == bear));
        }

        static Permanent Setup(TestGame game, bool client, bool devoted)
        {
            var heliod = (Permanent)game.Place(game.Alice, Heliod);
            game.Place(game.Alice, "Glorious Anthem");
            if (devoted) game.Place(game.Alice, "Glorious Anthem");
            game.SetAgent(game.Alice, client ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
            return heliod;
        }
    }
}
