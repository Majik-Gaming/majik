using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class EchoAcquisitionInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ZeroPriceStillOffersTwoIndependentPayments(bool copy)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var definition = CardDefinition.Creature("Echo fixture", "{1}", 1, 1)
            .WithAbility(EchoFactory.Frame(new CostDef.Mana("{0}")));
        if (!copy) definition.WithAbility(EchoFactory.Frame(new CostDef.Mana("{0}")));
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(definition.Build(), you));
        var offers = new List<string>();
        game.Script(you).OtherDeclarativeYesNoAnswer = question =>
        {
            offers.Add(question);
            return offers.Count == 2;
        };
        game.SetTurn(you);
        if (copy)
        {
            game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
            {
                var stack = game.Services.Stack;
                var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
                Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, entry, you, game.Services.EventBus));
                return PriorityAction.Pass;
            });
        }

        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(2, offers.Count);
        Assert.All(offers, question => Assert.Contains("pay {0}", question));
        Assert.Same(source, Assert.Single(you.Zones.Graveyard.CardsView));
    }

    [Fact]
    public async Task AnOldFiringCannotSacrificeTheObjectThatCameBack()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Echo fixture", "{1}", 1, 1)
                .WithAbility(EchoFactory.Frame(new CostDef.Mana("{0}"))).Build(), you));
        var before = source.Ref;
        var offers = 0;
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => { offers++; return false; };
        game.SetTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
            game.Leave(source, ZoneType.Exile);
            game.MoveOntoBattlefield(you, source);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.NotEqual(before, source.Ref);
        Assert.Equal(1, offers);
        Assert.True(source.IsPresentOnBattlefield);

        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(2, offers);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    [Fact]
    public async Task ACopyUsesItsControllersOwnUpkeepHistory()
    {
        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var previous = game.Bob;
        var source = (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Echo fixture", "{1}", 1, 1)
            .WithAbility(EchoFactory.Frame(new CostDef.Mana("{0}"))).Build(), previous);
        game.SetTurn(previous);
        await game.BeginStepAsync(StepStateType.Upkeep);
        game.Enter(previous, source);
        source.ChangeController(you);

        var copiesAsked = 0;
        game.Script(previous).OtherDeclarativeYesNoAnswer = _ => { copiesAsked++; return false; };
        game.Script(you).QueueYesNo(true);
        game.SetTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            var stack = game.Services.Stack;
            Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, Assert.Single(stack.TargetableEntries().OfType<StackEntry>()),
                previous, game.Services.EventBus));
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.Upkeep);

        Assert.Equal(1, copiesAsked);
        Assert.True(source.IsPresentOnBattlefield);
        Assert.Same(you, source.Controller);
    }

    [Fact]
    public async Task CounteredEchoDoesNotTriggerDuringAnExtraUpkeep()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var source = game.Place(you, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Echo fixture", "{1}", 1, 1)
                .WithAbility(EchoFactory.Frame(new CostDef.Mana("{0}"))).Build(), you));
        var stifle = game.Place(game.Bob, "Stifle", ZoneType.Hand);
        game.SetTurn(you);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            game.AddMana(game.Bob, "U");
            game.Script(game.Bob).QueueTargets([Assert.Single(game.Services.Stack.TargetableEntries())]);
            return new PriorityAction.CastSpell(stifle, []);
        });
        var offers = 0;
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => { offers++; return false; };
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(ZoneType.Graveyard, stifle.Zone);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.Equal(0, offers);
        Assert.True(source.IsPresentOnBattlefield);
    }
}
