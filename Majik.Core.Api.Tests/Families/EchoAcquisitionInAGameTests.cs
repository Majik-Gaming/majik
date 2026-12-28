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
}
