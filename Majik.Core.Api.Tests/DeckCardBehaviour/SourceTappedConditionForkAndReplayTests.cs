using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>Cynical Loner's Survival trigger with the Loner destroyed in response, in a game replayed from a save and in a
/// copy of the game (CR 603.4, 608.2h).</summary>
public sealed class SourceTappedConditionForkAndReplayTests
{
    private const string Loner = "Cynical Loner";

    private static LiveTable Build(int seats)
    {
        var alice = new Seat(Battlefield: [Loner], Library: ["Lightning Bolt", "Island", "Island", "Island"]);
        var bob = new Seat(Hand: ["Murder"], Battlefield: ["Swamp", "Swamp", "Swamp"]);
        return seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayedAfterTheLonerDiedTheTriggerStillSearches(int seats)
    {
        var table = Build(seats);
        using var live = table.Facade;
        table.KeepOpeningHands = true;
        var loner = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Loner);
        var murder = table.In(table.Bob, ZoneType.Hand, "Murder");
        table.Attack.Add(loner.InstanceId);
        table.TargetOrder.Enqueue(loner.InstanceId);
        table.PreferTargets.Add(table.Alice.Zones.Library.GetCards().First(c => c.Name == "Lightning Bolt").InstanceId);

        GameSnapshot? saved = null;
        table.Observe = prompt =>
        {
            if (saved is null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) && table.StackCount == 1
                && loner.Zone == ZoneType.Graveyard && murder.Zone == ZoneType.Graveyard)
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
        };
        await table.RunAsync(
            _ => null,
            prompt => prompt.PlayerId == table.Bob.Id && table.Facade.CurrentPhase == StepStateType.PostCombatMain
                && table.StackCount == 1 && murder.Zone == ZoneType.Hand
                    ? LiveTable.Cast(murder) : null);
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.Equal(ZoneType.Graveyard, loner.Zone);
        Assert.Contains(table.Alice.Zones.Graveyard.GetCards(), c => c.Name == "Lightning Bolt"); // searched for

        using var replay = await GameFacade.FromSnapshot(saved, () => Build(seats).Facade).WaitAsync(HangGuard.Bound);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(replay.LiveStack.GetAll()));
        Assert.NotEqual(Assert.IsAssignableFrom<Card>(firing.Source).Ref, firing.SourceObject);
        Assert.True(firing.CanBePutOnStack());
    }

    // The bots search in a copy of the game: there the condition is about the copy's Loner, not the original's.
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public void InAForkTheTriggerAsksAboutTheForksOwnLoner(int seats, bool tappedInTheFork)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var original = (Permanent)game.Place(game.Alice, Loner);
        if (!tappedInTheFork) original.Tap();
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);

        var fork = SandboxGame.From(game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var alice = fork.Game.Players.Single(p => p.Name == game.Alice.Name);
        var loner = (Permanent)alice.Zones.Battlefield.GetCards().Single(c => c.Name == Loner);
        Assert.NotSame(original, loner);
        if (tappedInTheFork) loner.Tap(); else loner.Untap();

        var trigger = Assert.Single(loner.Abilities.OfType<TriggeredAbility>()).NewFiring();
        trigger.NameSourceObject(null);
        Assert.Equal(tappedInTheFork, trigger.CanBePutOnStack());
        fork.Game.Services.Zones.MoveCard(loner, ZoneType.Battlefield, ZoneType.Graveyard);
        Assert.Equal(tappedInTheFork, trigger.CanBePutOnStack());
    }

    // A copy of a game does not carry a trigger built by hand-written code, tapped source or not: true before this change.
    [Theory(Skip = "Blocked by https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=342216131")]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForkCarriesTheWaitingFiringOfADeadLoner(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var loner = (Permanent)game.Place(game.Alice, Loner);
        loner.Tap();
        game.SetTurn(game.Alice, StepStateType.PostCombatMain);
        game.Services.Triggers.EvaluateTriggers(new StepStartedEvent(StepStateType.PostCombatMain, game.Alice));
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(
            game.Alice, game.Players.ToDictionary(p => p, p => (IPlayerAgent)game.Script(p)), game.Context());
        game.Leave(loner, ZoneType.Graveyard);

        var fork = SandboxGame.From(game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete, string.Join(", ", fork.State.OccurrenceIssues));
        Assert.True(Assert.IsType<TriggeredAbility>(Assert.Single(fork.Game.Services.Stack.GetAll())).CanBePutOnStack());
    }
}
