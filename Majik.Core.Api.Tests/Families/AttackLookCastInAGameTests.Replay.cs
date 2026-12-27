using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class AttackLookCastInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [InlineData(null)]
    public async Task TheFourthSeatsPrivateAttackLookReplaysWithTheSameBottomOrder(bool? decline)
    {
        const int seed = 471591;
        static GameFacade Position() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Battlefield: [Dragon, "Guttersnipe"],
                Library: [.. Enumerable.Repeat("Dark Ritual", 14), .. Enumerable.Repeat("Forest", 10)], Wastes: 0)).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var chooser = live.Seats[3];
        var attacker = chooser.Zones.Battlefield.CardsView.Single(card => card.Name == Dragon);
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await NextPrompt(prompts);
        while (!prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)))
        {
            var command = prompt.AttackOptions?.Any(option => option.AttackerId == attacker.InstanceId) == true
                ? new DeclareAttackersCommand([new(attacker.InstanceId, live.Bob.Id)])
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await AnswerPrompt(live, prompts, prompt, command);
        }

        var viewed = CheckLook(live, prompt);
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var savedLibrary = save.State.Players.Single(seat => seat.Id == chooser.Id).Library.Cards;
        Assert.All(savedLibrary, card => Assert.Equal(Guid.Empty, card.InstanceId));
        if (decline is null)
        {
            await live.ConcedeAsync(chooser.Id).WaitAsync(HangGuard.Bound);
            Assert.True(chooser.HasLost);
            Assert.NotEqual(chooser.Id, (await NextPrompt(prompts)).PlayerId);
            Assert.True(live.LiveStack.IsEmpty);
            return;
        }
        var result = await FinishLook(live, prompts, prompt, decline.Value);

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(save, Position,
            game => game.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await NextPrompt(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var next)) restored = next;
        Assert.Equal(viewed, CheckLook(replay, restored));
        var nestedPrompts = Channel.CreateUnbounded<PromptDto>();
        using (DeterministicIdScope.Push(new DeterministicIdSource(seed)))
        using (var nested = await GameFacade.FromSnapshot(replay.SaveSnapshot(), Position,
            game => game.SubscribePrompts(p => nestedPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound))
        {
            var nestedLook = await NextPrompt(nestedPrompts);
            while (nestedPrompts.Reader.TryRead(out var nestedNext)) nestedLook = nestedNext;
            Assert.Equal(viewed, CheckLook(nested, nestedLook));
            await FinishLook(nested, nestedPrompts, nestedLook, !decline.Value);
            Assert.Equal(viewed, CheckLook(replay, restored));
        }

        var replayed = await FinishLook(replay, replayPrompts, restored, decline.Value);
        Assert.Equal(result.State, replayed.State);
        Assert.Equal(result.Bottom, replayed.Bottom);
    }

    private static Guid[] CheckLook(GameFacade game, PromptDto prompt)
    {
        var chooser = game.Seats[3];
        Assert.Equal(chooser.Id, prompt.PlayerId);
        Assert.Equal((0, 1), (prompt.ChoiceView!.Min, prompt.ChoiceView.Max));
        Assert.Null(prompt.SearchedLibraryOf);
        Assert.IsType<TriggeredAbility>(game.LiveStack.CurrentlyResolving);
        var top = chooser.Zones.Library.CardsView.Take(7).ToArray();
        Assert.Equal(7, top.Length);
        var ids = top.Select(card => card.InstanceId).ToArray();
        Assert.Equal(ids, prompt.LibraryView!.Select(card => card.InstanceId));
        Assert.Equal(top.Where(card => card.Name == "Dark Ritual").Select(card => card.InstanceId),
            prompt.Candidates!.Select(card => card.InstanceId));
        foreach (var opponent in game.Seats.Take(3))
        {
            var library = game.GetStateFor(opponent.Id)!.Players.Single(seat => seat.Id == chooser.Id).Library.Cards;
            Assert.All(library, card => Assert.Equal(Guid.Empty, card.InstanceId));
        }
        return ids;
    }

    private static async Task<(string State, Guid[] Bottom)> FinishLook(
        GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, bool decline)
    {
        var chooser = game.Seats[3];
        var outside = chooser.Zones.Library.CardsView.Skip(7).Select(card => card.InstanceId).ToArray();
        var chosen = decline ? (Guid?)null : prompt.Candidates!.First().InstanceId;
        var remaining = prompt.LibraryView!.Where(card => card.InstanceId != chosen).Select(card => card.InstanceId).Order();
        prompt = await AnswerPrompt(game, prompts, prompt, new ChooseLibraryPickCommand(chosen));
        while (!game.LiveStack.IsEmpty)
            prompt = await AnswerPrompt(game, prompts, prompt, new PassPriorityCommand());
        var library = chooser.Zones.Library.CardsView;
        Assert.Equal(outside, library.Take(outside.Length).Select(card => card.InstanceId));
        var bottom = library.Skip(outside.Length).Select(card => card.InstanceId).ToArray();
        Assert.Equal(remaining, bottom.Order());
        if (chosen is not null) Assert.Contains(chooser.Zones.Graveyard.CardsView, card => card.InstanceId == chosen);
        return (StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true), bottom);
    }

    private static Task<PromptDto> NextPrompt(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> AnswerPrompt(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await NextPrompt(prompts);
    }
}
