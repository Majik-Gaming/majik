using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntryEndStepInAGameTests
{
    private const string Landfall = "Landfall — Whenever a land you control enters, ";
    private const string Entry = "you may put a creature card from your hand onto the battlefield. That creature gains haste";
    private const string Rider = ". At the beginning of the next end step, put it on the bottom of your library. When you do, draw a card";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LandfallBottomsTheEntrantAndDrawsInSeparateFirings(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        PlaceWatcher(game);
        var entrant = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var top = you.Zones.Library.CardsView[0];
        game.Script(you).QueueFromHand(entrant);
        game.Enter(you, "Forest");

        await game.ResolveAsync();

        Assert.True(entrant.IsPresentOnBattlefield);
        Assert.True(entrant.HasEffectiveKeyword("Haste"));
        var sawDelayed = false;
        var sawReflexive = false;
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            Assert.IsType<DelayedTriggeredAbility>(game.Services.Stack.Top);
            Assert.True(entrant.IsPresentOnBattlefield);
            sawDelayed = true;
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            Assert.True(Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).IsReflexive);
            Assert.Same(entrant, you.Zones.Library.CardsView[^1]);
            Assert.Equal(ZoneType.Library, top.Zone);
            sawReflexive = true;
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.End);

        Assert.True(sawDelayed);
        Assert.True(sawReflexive);
        Assert.Equal(ZoneType.Hand, top.Zone);
    }

    private static TestGame Open(int seats)
    {
        var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        game.SetTurn(game.Alice);
        return game;
    }

    private static Permanent PlaceWatcher(TestGame game)
    {
        var text = Landfall + Entry + Rider + ".";
        var row = new CardEntity { Name = "Delayed Entry Fixture", TypeLine = "Enchantment", OracleText = text };
        var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(row, text));
        var frame = Assert.IsType<TriggeredAbilityDef>(TriggeredLineFamily.Frame(reading));
        var definition = CardDefinition.Enchantment(row.Name, "").WithAbility(frame).Build();
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
    }
}
