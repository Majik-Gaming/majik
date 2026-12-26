using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MayTapInAGameTests
{
    private const string Attack = "Whenever this creature attacks";
    private const string RaidersOffer = "you may tap an untapped non-Human creature you control. If you do, this creature gets +1/+1 and gains trample until end of turn";

    [Fact]
    public async Task AttackingRaiderTapsAGoblinForPowerAndTrample()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));
        var source = (Creature)game.Place(game.Alice, (Card)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Raider", "", 3, 2)
                .WithAbility(TriggerProductGame.Frame(Attack, RaidersOffer)).Build(), game.Alice));
        var goblin = (Permanent)game.Place(game.Alice, "Goblin Piker");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        game.Script(game.Alice).QueueYesNo(true);
        var observed = false;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            Assert.Equal(4, source.GetEffectivePower());
            Assert.Equal(3, source.GetEffectiveToughness());
            Assert.True(CombatAbilities.HasKeyword(source, "Trample"));
            Assert.True(goblin.IsTapped);
            observed = true;
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.True(observed);
    }
}
