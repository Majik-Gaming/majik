using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CurfewReplayTests
{
    private const int Seed = 352984824;

    [Fact]
    public async Task EarlierPublicChoiceIsReplayedAndTheNextPlayerCanChooseDifferently()
    {
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var listening = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var first = await Start(game, prompts);
        Assert.Equal(game.Bob.Id, first.PlayerId);
        Assert.DoesNotContain(nameof(ChooseTargetsCommand), first.ExpectedKinds);
        var second = await Answer(game, prompts, first, Pick(first, "Hill Giant"));
        Assert.Equal(game.Seats[2].Id, second.PlayerId);
        Assert.Contains("Hill Giant", second.Label);
        Assert.Contains(game.Bob.Zones.Battlefield.CardsView, card => card.Name == "Hill Giant");
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

        var moves = Returns(game);
        await Answer(game, prompts, second, Pick(second, "Grizzly Bears"));
        Assert.Equal(new[] { "Hill Giant", "Grizzly Bears" }, moves);
        Assert.Contains(game.Bob.Zones.Hand.CardsView, card => card.Name == "Hill Giant");
        var expected = Fingerprint(game);

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Restore(snapshot, replayPrompts);
        var replayed = await Next(replayPrompts);
        Assert.Equal(second.Label, replayed.Label);
        Assert.Equal(second.Candidates!.Select(card => card.InstanceId),
            replayed.Candidates!.Select(card => card.InstanceId));
        var replayMoves = Returns(replay);
        await Answer(replay, replayPrompts, replayed, Pick(replayed, "Grizzly Bears"));
        Assert.Equal(moves, replayMoves);
        Assert.Equal(expected, Fingerprint(replay));

        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(snapshot, forkPrompts);
        var forked = await Next(forkPrompts);
        await Answer(fork, forkPrompts, forked, Pick(forked, "Memnite"));
        Assert.Contains(fork.Seats[2].Zones.Hand.CardsView, card => card.Name == "Memnite");
        Assert.Equal(expected, Fingerprint(game));
    }

    [Fact]
    public async Task AConcessionRefreshesTheNextChoiceWithoutTheDepartedPlayersAnswer()
    {
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var listening = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var first = await Start(game, prompts);
        var second = await Answer(game, prompts, first, Pick(first, "Hill Giant"));
        Assert.Contains("Hill Giant", second.Label);

        await game.ConcedeAsync(game.Bob.Id).WaitAsync(HangGuard.Bound);
        var reasked = await Next(prompts);
        Assert.Equal(game.Seats[2].Id, reasked.PlayerId);
        Assert.DoesNotContain("Hill Giant", reasked.Label);
        await Answer(game, prompts, reasked, Pick(reasked, "Grizzly Bears"));

        Assert.Contains(game.Seats[2].Zones.Hand.CardsView, card => card.Name == "Grizzly Bears");
        Assert.DoesNotContain(game.Bob.Zones.Hand.CardsView, card => card.Name == "Hill Giant");
    }

    private static List<string> Returns(GameFacade game)
    {
        var moves = new List<string>();
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is { FromZone: ZoneType.Battlefield, ToZone: ZoneType.Hand })
                moves.Add(move.Card.Name);
        });
        return moves;
    }

    private static GameFacade Position()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        return LiveTable.Create(new Seat(Hand: ["Curfew"], Battlefield: ["Island"]),
            new Seat(Battlefield: ["Hill Giant", "Darksteel Myr"]),
            new Seat(Battlefield: ["Grizzly Bears", "Memnite"])).Facade;
    }

    private static async Task<PromptDto> Start(GameFacade game, Channel<PromptDto> prompts)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed)).WaitAsync(HangGuard.Bound);
        var prompt = await Next(prompts);
        for (var i = 0; i < 60; i++)
        {
            if (prompt.ExpectedKinds.Contains(nameof(ChoiceCommand))
                && prompt.Label?.Contains("to return", StringComparison.Ordinal) == true) return prompt;
            var spell = game.Alice.Zones.Hand.CardsView.FirstOrDefault(card => card.Name == "Curfew");
            var cast = spell is not null && game.CurrentPhase == StepStateType.PreCombatMain && prompt.PlayerId == game.Alice.Id
                && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));
            var command = cast ? LiveTable.Cast(spell!)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, prompts, prompt, command);
        }
        throw new InvalidOperationException("Curfew did not ask for the first return choice.");
    }

    private static ChoiceCommand Pick(PromptDto prompt, string name) =>
        new(prompt.ChoiceView!.Kind, [Assert.Single(prompt.Candidates!, card => card.Name == name).InstanceId]);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static Task<GameFacade> Restore(GameSnapshot save, Channel<PromptDto> prompts) =>
        GameFacade.FromSnapshot(save, Position, game => game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt)))
            .WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts)
    {
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        return current;
    }

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
