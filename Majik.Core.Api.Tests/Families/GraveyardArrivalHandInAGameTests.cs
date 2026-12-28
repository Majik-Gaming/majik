using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(ReturnGraveyardArrivalsActivationFamily.FamilyName)]
public sealed class GraveyardArrivalHandInAGameTests
{
    private const string NoRest = "No Rest for the Wicked";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => PlaySacrifice(name, 2, false));

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public Task SacrificeReturnsToItsControllersHand(int seats, bool copy) => PlaySacrifice(NoRest, seats, copy);

    private static async Task PlaySacrifice(string name, int seats, bool copy)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var foe = game.Players[^1];
        var source = copy
            ? ScenarioKit.Steal(game, foe, game.Alice, name)
            : Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, game.Alice, name, "1B"));
        if (!copy) await game.ResolveAsync();
        var recent = game.Place(game.Alice, "Hill Giant");
        var opposing = game.Place(foe, "Goblin Piker");
        var old = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        ScenarioKit.Leave(game, recent);
        ScenarioKit.Leave(game, opposing);

        var activation = source.Abilities.OfType<ActivatedAbility>().Single();
        Assert.True(await game.ActivateAsync(game.Alice, activation));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        if (copy)
        {
            using var scope = game.Game.EnterScope();
            OntoTheStack.CopyActivation(game.Services.Stack, Assert.IsType<StackActivation>(game.Services.Stack.Top),
                foe, game.Services.EventBus);
        }
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, recent.Zone);
        Assert.Equal(copy ? ZoneType.Hand : ZoneType.Graveyard, opposing.Zone);
        Assert.Equal(ZoneType.Graveyard, old.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndStepReturnAfterAPreviousTurnWasCleared(int seats)
    {
        using var game = NewGame(seats);
        var old = game.Place(game.Alice, "Grizzly Bears");
        ScenarioKit.Leave(game, old);
        await game.RunTurnAsync(game.Bob);
        game.SetTurn(game.Alice);
        var recent = game.Place(game.Alice, "Hill Giant");
        ScenarioKit.Leave(game, recent);
        var crawler = await ScenarioKit.Cast(game, game.Alice, "Gleancrawler", "3GGG");
        await game.ResolveAsync();
        Assert.True(Assert.IsAssignableFrom<Permanent>(crawler).HasEffectiveKeyword("Trample"));
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Hand, recent.Zone);
        Assert.Equal(ZoneType.Graveyard, old.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task CombatReturnCanBeDeclined(int seats, bool accept)
    {
        using var game = NewGame(seats);
        var foe = game.Players[^1];
        var source = Assert.IsAssignableFrom<Permanent>(await ScenarioKit.Cast(game, game.Alice, "Fell Shepherd", "5BB"));
        await game.ResolveAsync();
        source.ClearSummoningSickness();
        var recent = game.Place(game.Alice, "Hill Giant");
        var target = game.Place(foe, "Grizzly Bears");
        var other = game.Place(game.Alice, "Llanowar Elves");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            ScenarioKit.Leave(game, recent);
            game.AddMana(game.Alice, "B");
            return new PriorityAction.ActivateAbility(source.Abilities.OfType<ActivatedAbility>().Single(), []);
        });
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueChoice(_ => [other]);
        game.Script(game.Alice).QueueYesNo(accept);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, foe)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(accept ? ZoneType.Hand : ZoneType.Graveyard, recent.Zone);
        Assert.Equal(accept ? ZoneType.Hand : ZoneType.Graveyard, other.Zone);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }

    private static TestGame NewGame(int seats)
    {
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }
}
