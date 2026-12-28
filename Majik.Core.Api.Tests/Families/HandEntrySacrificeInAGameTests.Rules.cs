using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntrySacrificeInAGameTests
{
    [Theory]
    [InlineData("a creature", "Sacrifice that artifact at the beginning of the next end step")]
    [InlineData("an artifact", "Sacrifice the creature at the beginning of the next end step")]
    [InlineData("a planeswalker", "At the beginning of the next end step, sacrifice that creature")]
    [InlineData("a creature", "Its controller sacrifices it at the beginning of the next end step")]
    public void AnUnboundSacrificePronounIsRefused(string noun, string rider) =>
        Assert.Null(HandEntryEndStepWords.Read($"you may put {noun} card from your hand onto the battlefield. {rider}"));

    [Theory]
    [InlineData("decline")]
    [InlineData("no eligible card")]
    [InlineData("blink")]
    [InlineData("phase")]
    [InlineData("gone")]
    [InlineData("controller leaves")]
    public async Task AnEntrantIsSacrificedOnlyWhileItIsTheOriginalPresentObject(string change)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you);
        var source = game.Place(you, "Sneak Attack");
        var entrant = (Permanent)game.Place(you, "Hill Giant", change == "no eligible card" ? ZoneType.Library : ZoneType.Hand);
        await Activate(game, source, change == "decline" ? null : entrant);

        if (change is "blink" or "gone")
        {
            game.Leave(entrant, ZoneType.Exile);
            if (change == "blink") game.MoveOntoBattlefield(you, entrant);
        }
        if (change == "phase") entrant.SetPhasedStatus(new(you.Id));
        if (change == "controller leaves")
        {
            using (game.Game.EnterScope()) game.Game.Leave(you, LeaveReason.Conceded);
            Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        }

        var zone = entrant.Zone;
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.SetTurn(game.Bob);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(zone, entrant.Zone);
        Assert.Empty(sacrifices);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        if (change == "blink") Assert.False(entrant.HasEffectiveKeyword("Haste"));
        if (change == "phase")
        {
            entrant.SetPhasedStatus(null);
            await game.BeginStepAsync(StepStateType.End);
            Assert.True(entrant.IsPresentOnBattlefield);
            Assert.True(entrant.HasEffectiveKeyword("Haste"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ControlIsReadAsTheSacrificeResolves(bool givenBack)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you);
        var source = game.Place(you, "Sneak Attack");
        var entrant = (Permanent)game.Place(you, "Hill Giant", ZoneType.Hand);
        await Activate(game, source, entrant);
        entrant.ChangeController(game.Bob);
        string? text = null;
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            var entry = Assert.IsType<StackEntry>(Assert.Single(game.Services.Stack.TargetableEntries()));
            text = EventPayloadBuilder.TriggerText(Assert.IsAssignableFrom<ITriggeredAbility>(entry.Object));
            if (givenBack) entrant.ChangeController(you);
            return PriorityAction.Pass;
        });
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        await game.BeginStepAsync(StepStateType.End);

        Assert.Equal("Sacrifice the creature at the beginning of the next end step", text);
        Assert.Equal(givenBack ? 1 : 0, sacrifices.Count);
        Assert.Equal(givenBack ? ZoneType.Graveyard : ZoneType.Battlefield, entrant.Zone);

        // CR 603.7b: the ability is used up, so a creature that comes back later stays.
        if (!givenBack) entrant.ChangeController(you);
        game.SetTurn(game.Bob, turn: 2);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(!givenBack, entrant.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoActivationsInAnEndStepWaitForTheNextEndStepAndEachKeepsItsOwnEntrant(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var source = game.Place(you, "Sneak Attack");
        var first = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var second = game.Place(you, "Hill Giant", ZoneType.Hand);
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        game.Script(you).QueueFromHand(second);
        game.Script(you).QueueFromHand(first);
        game.Script(you).QueuePriorityAt(StepStateType.End, _ => Enter());
        game.Script(you).QueuePriorityAt(StepStateType.End, _ => Enter());

        await game.BeginStepAsync(StepStateType.End);

        Assert.True(first.IsPresentOnBattlefield);
        Assert.True(second.IsPresentOnBattlefield);
        Assert.Equal(2, game.Services.Triggers.WaitingOrDelayed.Count());
        game.Leave(source, ZoneType.Exile);
        game.SetTurn(game.Bob);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        DelayedTriggeredAbility? copy = null;
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            var entry = Assert.IsType<StackEntry>(game.Services.Stack.TargetableEntries().Last());
            copy = OntoTheStack.CopyDelayed(game.Services.Stack, entry, you, game.Services.EventBus);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.End);
        Assert.NotNull(copy);
        Assert.Equal(2, sacrifices.Count);
        Assert.All(new[] { first, second }, card => Assert.Equal(ZoneType.Graveyard, card.Zone));

        PriorityAction Enter()
        {
            game.AddMana(you, "R");
            return new PriorityAction.ActivateAbility(ability, []);
        }
    }

    private static async Task Activate(TestGame game, ICard source, ICard? entrant)
    {
        var you = game.Alice;
        game.Script(you).QueueFromHand(entrant);
        game.AddMana(you, "R");
        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();
    }
}
