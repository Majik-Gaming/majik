using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DepartureConditionReplayTests
{
    private const int Seed = 356322359;

    [Fact]
    public async Task ABlowflyTargetPromptCanBeSavedAndAnsweredIndependently()
    {
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var observed = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var clasp = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Contagion Clasp");
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (!BlowflyChoice(live, prompt))
        {
            GameCommand action;
            if (prompt.LegalActions?.CastableCardIds.Contains(clasp.InstanceId) == true)
                action = LiveTable.Cast(clasp);
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                action = new ChooseManaCommand([]);
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                action = new ChooseTargetsCommand([Find(live, 0, "Memnite").InstanceId]);
            else action = SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, action);
        }

        var original = Fingerprint(live);
        var first = Find(live, 1, "Grizzly Bears").InstanceId;
        var second = Find(live, 3, "Grizzly Bears").InstanceId;
        var choices = CandidateIds(prompt);
        Assert.Equal(new[] { first, second }.Order(), choices);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var forward = await Replay(first);
        var reverse = await Replay(second);
        Assert.NotEqual(forward, reverse);
        Assert.Equal(original, Fingerprint(live));
        Assert.Equal(forward, await Finish(live, prompts, prompt, first));

        var concessionPrompts = Channel.CreateUnbounded<PromptDto>();
        using var afterConcession = await Restore(snapshot, concessionPrompts);
        _ = await Latest(concessionPrompts);
        var surviving = await LiveTable.ConcedeAndReadPromptAsync(afterConcession, afterConcession.Bob.Id, concessionPrompts.Reader);
        Assert.Equal(second, Assert.Single(CandidateIds(surviving)));
        await Finish(afterConcession, concessionPrompts, surviving, second);

        async Task<string> Replay(Guid target)
        {
            var repeated = Channel.CreateUnbounded<PromptDto>();
            using var game = await Restore(snapshot, repeated);
            var restored = await Latest(repeated);
            Assert.Equal(original, Fingerprint(game));
            Assert.Equal(choices, CandidateIds(restored));
            Assert.Equal(prompt.PlayerId, restored.PlayerId);
            return await Finish(game, repeated, restored, target);
        }
    }

    private static GameFacade Position()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var you = new Seat(Hand: ["Contagion Clasp"], Battlefield: ["Blowfly Infestation", "Memnite", "Wastes", "Wastes"]);
        var foe = new Seat(Battlefield: ["Grizzly Bears"]);
        return LiveTable.Create(you, foe, new Seat(), foe).Facade;
    }

    private static bool BlowflyChoice(GameFacade game, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
        && game.Alice.Zones.Graveyard.CardsView.Any(card => card.Name == "Memnite");

    private static Guid[] CandidateIds(PromptDto prompt) =>
        Assert.IsAssignableFrom<IReadOnlyList<CardSnapshotDto>>(prompt.Candidates).Select(card => card.InstanceId).Order().ToArray();

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, Guid target)
    {
        var placed = new List<Guid>();
        game.EventBus.Subscribe<CounterAddedEvent>(counter =>
        {
            if (counter.CounterType == CounterType.MinusOneMinusOne) placed.Add(counter.Target.InstanceId);
        });
        prompt = await Answer(game, prompts, prompt, new ChooseTargetsCommand([target]));
        while (game.LiveStack.Count > 0)
            prompt = await Answer(game, prompts, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        Assert.Equal(target, Assert.Single(placed));
        return Fingerprint(game);
    }

    private static Permanent Find(GameFacade game, int seat, string name) =>
        game.Seats[seat].Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == name);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static Task<GameFacade> Restore(GameSnapshot snapshot, Channel<PromptDto> prompts) =>
        GameFacade.FromSnapshot(snapshot, Position, facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt)))
            .WaitAsync(HangGuard.Bound);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Latest(Channel<PromptDto> prompts)
    {
        var prompt = await Next(prompts);
        while (prompts.Reader.TryRead(out var later)) prompt = later;
        return prompt;
    }

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
