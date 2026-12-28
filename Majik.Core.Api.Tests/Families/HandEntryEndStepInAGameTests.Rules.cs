using Majik.Bot;
using Majik.Core.Abilities;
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

public sealed partial class HandEntryEndStepInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task EitherEndStepAbilityCanBeCounteredOnItsOwn(int seats, bool counterDraw)
    {
        using var game = Open(seats);
        var you = game.Alice;
        PlaceWatcher(game);
        var entrant = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var stifle = game.Place(game.Bob, "Stifle", ZoneType.Hand);
        var top = you.Zones.Library.CardsView[0];
        game.Script(you).QueueFromHand(entrant);
        game.Enter(you, "Forest");
        await game.ResolveAsync();
        var countered = false;
        if (counterDraw) game.Script(game.Bob).QueuePriorityAt(StepStateType.End, _ => PriorityAction.Pass);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.End, _ =>
        {
            var entry = Assert.Single(game.Services.Stack.TargetableEntries());
            var trigger = Assert.IsAssignableFrom<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Equal(counterDraw, trigger.IsReflexive);
            game.AddMana(game.Bob, "U");
            game.Script(game.Bob).QueueTargets([entry]);
            countered = true;
            return new PriorityAction.CastSpell(stifle, []);
        });

        await game.BeginStepAsync(StepStateType.End);

        Assert.True(countered);
        Assert.Empty(game.Script(game.Bob).ActionsReversed);
        Assert.Equal(ZoneType.Graveyard, stifle.Zone);
        Assert.Equal(ZoneType.Library, top.Zone);
        Assert.Equal(counterDraw ? ZoneType.Library : ZoneType.Battlefield, entrant.Zone);
        if (!counterDraw) Assert.True(entrant.HasEffectiveKeyword("Haste"));
    }

    [Theory]
    [InlineData(2, "decline")]
    [InlineData(2, "redirect")]
    [InlineData(2, "gone")]
    [InlineData(2, "blink")]
    [InlineData(2, "phase")]
    [InlineData(4, "decline")]
    [InlineData(4, "redirect")]
    [InlineData(4, "gone")]
    [InlineData(4, "blink")]
    [InlineData(4, "phase")]
    public async Task OnlyThePresentOriginalEntrantCanMove(int seats, string change)
    {
        using var game = Open(seats);
        var you = game.Alice;
        PlaceWatcher(game);
        if (change == "redirect") game.Place(game.Bob, "Containment Priest");
        var entrant = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Script(you).QueueFromHand(change == "decline" ? null : entrant);
        game.Enter(you, "Forest");
        await game.ResolveAsync();
        if (change is "gone" or "blink")
        {
            game.Leave(entrant, ZoneType.Exile);
            if (change == "blink") game.MoveOntoBattlefield(you, entrant);
        }
        if (change == "phase") entrant.SetPhasedStatus(new(you.Id));

        if (change == "redirect") Assert.Equal(ZoneType.Exile, entrant.Zone);
        var draws = game.Record<CardDrawnEvent>();
        var prior = fired.Count;
        var zone = entrant.Zone;
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(draws);
        Assert.Equal(zone, entrant.Zone);
        Assert.Equal(change is "decline" or "redirect" ? 0 : 1, fired.Count - prior);

        if (change == "phase") entrant.SetPhasedStatus(null);
        prior = fired.Count;
        game.SetTurn(game.Bob, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(prior, fired.Count);
        Assert.Equal(zone, entrant.Zone);
        Assert.Empty(draws);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task CommanderReplacementDeterminesWhetherTheMoveEarnedADraw(int seats, bool useCommand)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null,
            dave: seats == 4 ? seat : null, format: GameFormat.Commander);
        var you = game.Alice;
        var source = PlaceWatcher(game);
        var entrant = (Permanent)Assert.Single(game.CommandersOf(you));
        game.Script(you).QueueYesNo(false);
        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardAsync(entrant, ZoneType.Command, ZoneType.Hand,
                ResolutionContext.For(you, null, game.Context(you), null));
        Assert.Equal(ZoneType.Hand, entrant.Zone);
        game.Script(you).QueueFromHand(entrant);
        game.Enter(you, "Forest");
        await game.ResolveAsync();
        entrant.ChangeController(game.Bob);
        game.Leave(source, ZoneType.Exile);
        game.Script(you).QueueYesNo(useCommand);
        var draws = game.Record<CardDrawnEvent>();

        game.SetTurn(game.Bob, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.End);

        Assert.Equal(useCommand ? ZoneType.Command : ZoneType.Library, entrant.Zone);
        if (useCommand) Assert.Empty(draws);
        else
        {
            Assert.Same(entrant, you.Zones.Library.CardsView[^1]);
            Assert.Same(you, Assert.Single(draws).Player);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheNormalDrawReplacementCanReplaceTheReflexiveDraw(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        PlaceWatcher(game);
        game.Place(you, "Abundance");
        var entrant = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var top = you.Zones.Library.CardsView[0];
        game.Script(you).QueueFromHand(entrant);
        game.Enter(you, "Forest");
        await game.ResolveAsync();
        var drawn = game.Record<CardDrawnEvent>();
        var revealed = game.Record<CardRevealedEvent>();
        game.Script(you).QueueMode(1);

        await game.BeginStepAsync(StepStateType.End);

        Assert.Empty(drawn);
        Assert.Same(top, Assert.Single(revealed).Card);
        Assert.Equal(ZoneType.Hand, top.Zone);
        Assert.Same(entrant, you.Zones.Library.CardsView[^1]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AConcedingControllersDelayedAbilityIsRemoved(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        PlaceWatcher(game);
        var entrant = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.Script(you).QueueFromHand(entrant);
        game.Enter(you, "Forest");
        await game.ResolveAsync();
        Assert.IsType<DelayedTriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));

        using (game.Game.EnterScope()) game.Game.Leave(you, LeaveReason.Conceded);

        Assert.True(you.HasLost);
        if (seats == 2) Assert.Same(game.Bob, game.Game.Standing.Winner);
        else
        {
            Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
            Assert.Equal(ZoneType.None, entrant.Zone);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntryDuringAnEndStepWaitsForTheNextPlayersEndStep(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        PlaceWatcher(game);
        var entrant = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.Script(you).QueueFromHand(entrant);
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            game.Enter(you, "Forest");
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.End);
        Assert.True(entrant.IsPresentOnBattlefield);
        game.SetTurn(game.Bob, StepStateType.PostCombatMain);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Same(entrant, you.Zones.Library.CardsView[^1]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoLandfallFiringsAndACopyReturnTheirOwnEntrantsEvenWhenTheSourceLeaves(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var watcher = PlaceWatcher(game);
        Permanent[] entrants = [(Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand),
            (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand), (Permanent)game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand)];
        var forest = game.Place(you, "Forest", ZoneType.Hand);
        var island = game.Place(you, "Island", ZoneType.Hand);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new(forest, ZoneType.Battlefield, you), new(island, ZoneType.Battlefield, you)]);
        await CounterAbilityGame.PutPending(game, you);
        using (game.Game.EnterScope())
            OntoTheStack.CopyTriggeredMode(game.Services.Stack, Assert.IsType<StackEntry>(game.Services.Stack.TargetableEntries().First()), game.Bob,
                game.Services.EventBus);
        game.Leave(watcher, ZoneType.Exile);
        game.Script(you).QueueFromHand(entrants[0]);
        game.Script(you).QueueFromHand(entrants[1]);
        game.Script(game.Bob).QueueFromHand(entrants[2]);
        await game.ResolveAsync();
        Assert.All(entrants, card => Assert.True(card.IsPresentOnBattlefield));

        var draws = game.Record<CardDrawnEvent>();
        await game.BeginStepAsync(StepStateType.End);
        Assert.All(entrants, entrant => Assert.Equal(ZoneType.Library, entrant.Zone));
        Assert.Equal(2, draws.Count(draw => draw.Player == you));
        Assert.Single(draws, draw => draw.Player == game.Bob);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheDelayedAbilityLetsItsControllerDrawForTheSameEntrant(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        PlaceWatcher(game);
        var entrant = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.Script(you).QueueFromHand(entrant);
        game.Enter(you, "Forest");
        await game.ResolveAsync();

        var draws = game.Record<CardDrawnEvent>();
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            var original = Assert.IsType<StackEntry>(Assert.Single(game.Services.Stack.TargetableEntries()));
            OntoTheStack.CopyDelayed(game.Services.Stack, original, game.Bob, game.Services.EventBus);
            return PriorityAction.Pass;
        });

        await game.BeginStepAsync(StepStateType.End);

        Assert.Same(entrant, you.Zones.Library.CardsView[^1]);
        Assert.Same(game.Bob, Assert.Single(draws).Player);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheBotsPreferAnImmediateBenefitOnAnOpponentsTurn(int seats, bool shipped)
    {
        using var game = Open(seats);
        var you = game.Alice;
        game.SetTurn(game.Bob, StepStateType.PostCombatMain);
        PlaceWatcher(game);
        var expensive = game.Place(you, "Hill Giant", ZoneType.Hand);
        var immediate = game.Place(you, "Elvish Visionary", ZoneType.Hand);
        game.SetAgent(you, shipped ? BotSeat.Create(you, "Default", 618, "heuristic") : new HeuristicBotAgent());
        var draws = game.Record<CardDrawnEvent>();
        game.Enter(you, "Forest");

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, expensive.Zone);
        Assert.True(immediate.IsPresentOnBattlefield);
        Assert.Single(draws, draw => draw.Player == you);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Same(immediate, you.Zones.Library.CardsView[^1]);
        Assert.Equal(2, draws.Count(draw => draw.Player == you));
    }
}
