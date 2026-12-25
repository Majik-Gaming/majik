using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticDoesNotUntapInAGameTests
{
    private static TestGame Table(int seats)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        return new(alice: Seat(), bob: Seat(), carol: seats >= 3 ? Seat() : null, dave: seats >= 4 ? Seat() : null);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OnlyTheHostControllersCrownReleasesTheHost(int seats)
    {
        using var game = Table(seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var attacker = (Creature)game.Place(game.Bob, "Hill Giant");
        var aura = (Permanent)game.Place(game.Alice, "Fall from Favor");
        aura.AttachTo(host);
        host.Tap();
        game.Game.BecomeMonarch(game.Alice);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));

        await CheckFork(game, host, held: true);
        await game.RunTurnAsync(game.Bob);
        Assert.True(host.IsTapped);
        Assert.Same(game.Bob, game.Game.Monarch);
        await CheckFork(game, host, held: false);
        await game.RunTurnAsync(game.Bob, turn: 2 + seats);
        Assert.False(host.IsTapped);
    }

    private static async Task CheckFork(TestGame game, Permanent host, bool held)
    {
        var fork = SandboxGame.From(game.Players, new GameRandom(110), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var copy = (Permanent)fork.State.CardMap[host.InstanceId];
        using (fork.Driver.Open()) await fork.Driver.RunTurnAsync(copy.Controller!, 2);
        Assert.Equal(held, copy.IsTapped);
        Assert.True(host.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NobodyOrAThirdPlayerHoldsTheCrownThenControlChanges(int seats)
    {
        using var game = Table(seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Fall from Favor");
        aura.AttachTo(host);
        // CR 726.5. Until someone becomes monarch the static effect does nothing.
        host.Tap();
        await CheckFork(game, host, held: false);
        await game.RunTurnAsync(game.Bob);
        Assert.False(host.IsTapped);

        game.Game.BecomeMonarch(seats == 4 ? game.Carol : game.Alice);
        await game.RunTurnAsync(game.Bob, 2 + seats);
        Assert.False(host.IsTapped); // CR 502.3. A prohibition never taps its subject.
        host.Tap();
        await CheckFork(game, host, held: true);
        await game.RunTurnAsync(game.Bob, 2 + seats * 2);
        Assert.True(host.IsTapped);
        game.Game.BecomeMonarch(game.Bob);
        using (game.Game.EnterScope()) game.Services.Effects.Register(ControlEffects.Gain(host, game.Alice));
        await game.RunTurnAsync(game.Alice, 1 + seats * 3);
        Assert.True(host.IsTapped);
        game.Game.BecomeMonarch(game.Alice);
        await game.RunTurnAsync(game.Alice, 1 + seats * 4);
        Assert.False(host.IsTapped);
    }

    [Theory]
    [InlineData("leave", 2)]
    [InlineData("leave", 4)]
    [InlineData("blink", 2)]
    [InlineData("blink", 4)]
    [InlineData("lose", 2)]
    [InlineData("lose", 4)]
    [InlineData("face down", 2)]
    [InlineData("face down", 4)]
    public async Task OnlyALiveAbilityOnTheSameObjectApplies(string change, int seats)
    {
        using var game = Table(seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Dehydration");
        aura.AttachTo(host);
        host.Tap();
        await CheckFork(game, host, held: true);
        switch (change)
        {
            case "leave": game.Leave(aura, ZoneType.Graveyard); break;
            case "blink":
                game.Leave(host, ZoneType.Hand);
                game.Services.Zones.MoveCard(host, ZoneType.Hand, ZoneType.Battlefield, game.Bob);
                host.Tap();
                break;
            case "lose": game.Services.Effects.Register(AbilityEffects.LoseAll(aura)); break;
            case "face down": aura.MarkFaceDown(); break;
        }
        await CheckFork(game, host, held: false);
        await game.RunTurnAsync(game.Bob);
        Assert.False(host.IsTapped);
    }

    [Theory]
    [InlineData("Choke", 2)]
    [InlineData("Choke", 4)]
    [InlineData("Meekstone", 2)]
    [InlineData("Meekstone", 4)]
    public async Task TheGroupUsesTypesAndPowerAtTheStep(string name, int seats)
    {
        using var game = Table(seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        host.Tap();
        game.Place(game.Alice, name);
        await CheckFork(game, host, held: false);
        if (name == "Choke") game.Services.Effects.Register(TypeEffects.AddSubtype(host, CardSubtype.Island));
        else CountersService.Add(host, CounterType.PlusOnePlusOne);
        await CheckFork(game, host, held: true);
        await game.RunTurnAsync(game.Bob);
        Assert.True(host.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnUntapSpellStillWorksAndTheHostDoesNotSpendTheOrbsAllowance(int seats)
    {
        using var game = Table(seats);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Dehydration");
        aura.AttachTo(host);
        host.Tap();
        game.SetTurn(game.Alice);
        await ScenarioKit.Cast(game, game.Alice, "Refocus", "1U", host);
        await game.ResolveAsync();
        Assert.False(host.IsTapped);
        host.Tap();
        var lands = new[] { (Permanent)game.Place(game.Bob, "Island"), (Permanent)game.Place(game.Bob, "Forest"),
            (Permanent)game.Place(game.Bob, "Mountain") };
        foreach (var land in lands) land.Tap();
        game.Enter(game.Alice, Majik.Core.CardData.Factories.StaticOrbFactory.Create(game.Alice, game.Services.EventBus));
        await game.RunTurnAsync(game.Bob);
        Assert.True(host.IsTapped);
        Assert.Equal(2, lands.Count(land => !land.IsTapped));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyKeepsItsOwnRuleButStillUntapsInAnExtraStep(int seats)
    {
        using var game = Table(seats);
        var original = (Permanent)game.Place(game.Alice, "Nettle Sentinel");
        var copy = Assert.Single(TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones));
        game.Leave(original, ZoneType.Exile);
        copy.Tap();
        using var scope = game.Game.EnterScope();
        UntapStepRestrictions.MarkUntapsDuringOtherUntapSteps(copy, copy);
        await game.RunTurnAsync(game.Bob);
        Assert.True(copy.IsTapped);
        await game.RunTurnAsync(game.Alice, 1 + seats);
        Assert.False(copy.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChokeHoldsBothPlayersIslandsUntilTheLastSourceLeaves(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var first = await ScenarioKit.Cast(game, game.Alice, "Choke", "2G");
        await game.ResolveAsync();
        var second = game.Place(game.Bob, "Choke");
        var own = (Permanent)game.Place(game.Alice, "Island");
        var theirs = (Permanent)game.Place(game.Bob, "Island");
        own.Tap();
        theirs.Tap();
        await game.RunTurnAsync(game.Bob);
        Assert.True(theirs.IsTapped);
        game.Leave(second, ZoneType.Graveyard);
        await game.RunTurnAsync(game.Alice, 1 + seats);
        Assert.True(own.IsTapped);
        game.Leave(first, ZoneType.Graveyard);
        await game.RunTurnAsync(game.Bob, 2 + seats);
        Assert.False(theirs.IsTapped);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheSavedGameReplaysTheStepIncludingTheSourcesDeparture(int seats, bool concede)
    {
        GameFacade Position()
        {
            var owner = new Seat(Battlefield: ["Choke"]);
            var lands = new Seat(Battlefield: ["Forest", "Island"]);
            var table = seats == 2 ? LiveTable.Create(owner, lands) : LiveTable.Create(new Seat(), lands, owner, new Seat());
            foreach (var land in table.Bob.Zones.Battlefield.GetCards().OfType<Permanent>()) land.Tap();
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(110));
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 3, rng: new GameRandom(110));
        Task? departure = null;
        while (true)
        {
            var next = prompts.Reader.ReadAsync().AsTask();
            Assert.Same(next, await Task.WhenAny(next, game.FullGameTask!).WaitAsync(HangGuard.Bound));
            var prompt = await next;
            var priority = prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));
            if (priority && game.ActivePlayerId == game.Bob.Id) break;
            if (concede && priority && departure is null)
            {
                // CR 800.4a. Conceding refreshes the current player's prompt before it completes.
                departure = game.ConcedeAsync(game.Seats[2].Id);
                continue;
            }
            await game.SubmitAsync(SnapshotReplayTests.NextCommand(game, prompt) with { PlayerId = prompt.PlayerId })
                .WaitAsync(HangGuard.Bound);
        }
        if (concede) await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);
        var saved = game.SaveSnapshot();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(110));
        using var replay = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);
        foreach (var facade in new[] { game, replay })
        {
            var lands = facade.Bob.Zones.Battlefield.GetCards().OfType<Permanent>().ToDictionary(p => p.Name);
            Assert.False(lands["Forest"].IsTapped);
            Assert.Equal(!concede, lands["Island"].IsTapped);
        }
    }
}
