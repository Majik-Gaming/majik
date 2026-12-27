using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SecondRemovalTargetInAGameTests
{
    private const int ReplaySeed = 608;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SaveAndReplayKeepBothTargetIdentitiesAndTheResolutionOffer(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        using var live = ReplayPosition(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscribed = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var priority = await CastThroughFacade(live, prompts);
        var before = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount, includeStackIdentity: true);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var forward = await ReceiveRemovalOffer(live, prompts, priority);
        Assert.Equal("Exile Glorious Anthem?", forward.YesNoView?.Question);
        var pendingChoice = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, prompts, forward, accept: true);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, () => ReplayPosition(seats),
            game => game.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        Assert.Equal(before, StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount, includeStackIdentity: true));
        var restoredOffer = await ReceiveRemovalOffer(replay, replayPrompts, await Next(replayPrompts));
        Assert.Equal(forward.YesNoView, restoredOffer.YesNoView);
        Assert.Equal(expected, await Finish(replay, replayPrompts, restoredOffer, accept: true));

        using var forkIds = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await GameFacade.FromSnapshot(pendingChoice, () => ReplayPosition(seats),
            game => game.SubscribePrompts(prompt => forkPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var forkOffer = await Next(forkPrompts);
        Assert.Equal(forward.YesNoView, forkOffer.YesNoView);
        Assert.NotEqual(expected, await Finish(fork, forkPrompts, forkOffer, accept: false));
        Assert.Equal(ZoneType.Exile, Find(live, "Glorious Anthem", ZoneType.Exile).Zone);
    }

    [Fact]
    public async Task TheClientExplainsTheSecondTargetOnAnotherStep()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        using var facade = ReplayPosition(2);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscribed = facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var current = await CastThroughFacade(facade, prompts, StepStateType.Upkeep);
        while (!facade.LiveStack.IsEmpty)
            current = await Send(facade, prompts, current, new PassPriorityCommand());

        Assert.Equal(ZoneType.Exile, Find(facade, "Mind Stone", ZoneType.Exile).Zone);
        Assert.Equal(ZoneType.Battlefield, Find(facade, "Glorious Anthem").Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATargetOwnerCanLeaveBeforeOrDuringTheResolutionChoice(bool during)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        using var facade = ReplayPosition(4);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscribed = facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var priority = await CastThroughFacade(facade, prompts);
        var departed = facade.Seats[2];
        var second = Find(facade, "Glorious Anthem");
        if (during) await ReceiveRemovalOffer(facade, prompts, priority);

        await facade.ConcedeAsync(departed.Id).WaitAsync(HangGuard.Bound);
        var current = await Next(prompts);
        while (!facade.LiveStack.IsEmpty)
        {
            Assert.Null(current.YesNoView);
            current = await Send(facade, prompts, current, new PassPriorityCommand());
        }

        Assert.Null(current.YesNoView);
        Assert.DoesNotContain(second, departed.Zones.Exile.CardsView);
        Assert.Equal(ZoneType.Exile, Find(facade, "Mind Stone", ZoneType.Exile).Zone);
    }

    [Fact]
    public async Task AStackedSpellCanForkAndDeclineTheArtifactTokenOnlyInTheFork()
    {
        using var game = Table(4);
        game.SetTurn(game.Alice);
        var stone = game.Place(game.Bob, "Mind Stone");
        ICard token;
        using (game.Game.EnterScope()) token = TokenFactory.CreateTreasure(game.Carol, game.Services.Zones);
        Assert.True(await game.CastAsync(game.Alice, PutDust(game), stone, token));

        var fork = SandboxGame.From(game.Players, new GameRandom(ReplaySeed),
            _ => new ScriptedAgent { PlainAnswers = true, OtherOptionalAnswer = () => false },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var copiedStone = fork.State.CardMap[stone.InstanceId];
        var copiedToken = fork.State.CardMap[token.InstanceId];
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        Assert.Equal(ZoneType.Exile, copiedStone.Zone);
        Assert.Equal(ZoneType.Battlefield, copiedToken.Zone);
        Assert.Equal(ZoneType.Battlefield, stone.Zone);
        Assert.Equal(ZoneType.Battlefield, token.Zone);
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();
        Assert.Contains(moves, move => move.Card == token && move.ToZone == ZoneType.Exile);
        Assert.Equal(ZoneType.Exile, stone.Zone);
    }

    private static GameFacade ReplayPosition(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        string[][] initial =
        [
            [Dust, "Plains", "Plains", "Plains", "Plains"],
            seats == 2 ? ["Mind Stone", "Glorious Anthem"] : ["Mind Stone"],
            ["Glorious Anthem"],
            [],
        ];
        var setup = initial.Take(seats).Select((cards, index) => new SeatSetup($"Seat {index + 1}",
            cards.Concat(Enumerable.Repeat("Island", 16)).Select(name => DeckCardShellBuilder.Build(repo.GetByName(name)!))
                .ToList())).ToList();
        var facade = GameFacade.Create(new GameSetup(setup, repo, new GameOptions { UnprovedCardsArePlayable = true }));
        foreach (var player in facade.Seats)
            foreach (var card in player.Zones.Library.CardsView.Where(card => card.Name != "Island").ToArray())
                facade.Place(player, card, card.Name == Dust ? ZoneType.Hand : ZoneType.Battlefield);
        return facade;
    }

    private static ICard Find(GameFacade facade, string name, ZoneType zone = ZoneType.Battlefield) =>
        facade.Seats.SelectMany(player => player.Zones.GetZone(zone).CardsView).Single(card => card.Name == name);

    private static async Task<PromptDto> CastThroughFacade(GameFacade game, Channel<PromptDto> prompts,
        StepStateType castStep = StepStateType.PreCombatMain)
    {
        var source = Find(game, Dust, ZoneType.Hand);
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(ReplaySeed)).WaitAsync(HangGuard.Bound);
        var current = await Next(prompts);
        for (var i = 0; i < 40 && !current.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)); i++)
        {
            var cast = game.CurrentPhase == castStep && current.PlayerId == game.Alice.Id
                && current.LegalActions?.CastableCardIds.Contains(source.InstanceId) == true;
            current = await Send(game, prompts, current,
                cast ? LiveTable.Cast(source) : SnapshotReplayTests.NextCommand(game, current));
        }

        Assert.Contains(nameof(ChooseTargetsCommand), current.ExpectedKinds);
        var first = Find(game, "Mind Stone").InstanceId;
        var second = Find(game, "Glorious Anthem").InstanceId;
        current = await Send(game, prompts, current, new ChooseTargetsCommand([first]));
        Assert.Contains("optional", current.Label);
        if (castStep == StepStateType.Upkeep) Assert.Contains("won't be exiled", current.Label);
        Assert.DoesNotContain(current.Candidates!, candidate => candidate.InstanceId == first);
        current = await Send(game, prompts, current, new ChooseTargetsCommand([second]));
        while (game.LiveStack.IsEmpty)
            current = await Send(game, prompts, current, new ChooseManaCommand([]));
        Assert.Equal(new[] { first, second }, Assert.IsType<Spell>(game.LiveStack.Top).ChosenTargets.Cast<ICard>()
            .Select(card => card.InstanceId));
        return current;
    }

    private static async Task<PromptDto> ReceiveRemovalOffer(GameFacade game, Channel<PromptDto> prompts, PromptDto current)
    {
        for (var i = 0; i < 8 && current.YesNoView is null; i++)
            current = await Send(game, prompts, current, new PassPriorityCommand());
        Assert.NotNull(current.YesNoView);
        return current;
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto current, bool accept)
    {
        await Send(game, prompts, current, new ChooseYesNoCommand(accept));
        Assert.Equal(ZoneType.Exile, Find(game, "Mind Stone", ZoneType.Exile).Zone);
        var secondZone = accept ? ZoneType.Exile : ZoneType.Battlefield;
        Assert.Equal(secondZone, Find(game, "Glorious Anthem", secondZone).Zone);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<PromptDto> Send(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts)
    {
        var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) next = later;
        return next;
    }
}
