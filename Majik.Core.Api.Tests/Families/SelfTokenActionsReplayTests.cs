using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SelfTokenActionsReplayTests
{
    private const int Seed = 4991;
    private const string Chariot = "Esika's Chariot";
    private const string Commander = "Bello, Bard of the Brambles";

    [Fact]
    public async Task TheAttackCopyReplaysAtTheTargetPromptAndFromTheStack()
    {
        static GameFacade Position()
        {
            var game = LiveTable.CreateCommander(new Seat(Battlefield: [Chariot, "Craw Wurm"]), Commander,
                new Seat(), Commander).Facade;
            TokenFactory.CreatePredefined(PredefinedToken.Treasure, game.Alice);
            TokenFactory.CreatePredefined(PredefinedToken.Clue, game.Alice);
            return game;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => queue.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var source = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Chariot);
        var crew = source.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Label == "Crew 4");
        var wurm = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Craw Wurm");
        var prompt = await Next(queue);
        var crewed = false;
        while (!prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
        {
            GameCommand command;
            if (!crewed && prompt.PlayerId == live.Alice.Id && prompt.ExpectedKinds.Contains(nameof(ActivateAbilityCommand)))
            {
                crewed = true;
                command = new ActivateAbilityCommand(source.InstanceId, crew.Id);
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChoiceCommand)) && prompt.ChoiceView is { } choice
                     && prompt.Candidates?.Any(candidate => candidate.InstanceId == wurm.InstanceId) == true)
                command = new ChoiceCommand(choice.Kind, [wurm.InstanceId]);
            else if (prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)))
                command = new DeclareAttackersCommand([new(source.InstanceId, live.Bob.Id)]);
            else
                command = SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, queue, prompt, command);
        }

        var selecting = Save(live);
        prompt = await PickTreasure(live, queue, prompt);
        var stacked = Save(live);
        var expected = await Resolve(live, queue, prompt);

        foreach (var (snapshot, choosing) in new[] { (selecting, true), (stacked, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var repeated = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                game => game.SubscribePrompts(next => repeated.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(repeated);
            while (repeated.Reader.TryRead(out var latest)) restored = latest;
            if (choosing) restored = await PickTreasure(replay, repeated, restored);
            Assert.Equal(prompt.PlayerId, restored.PlayerId);
            Assert.Equal(expected, await Resolve(replay, repeated, restored));
        }
    }

    private static Task<PromptDto> PickTreasure(GameFacade game, Channel<PromptDto> queue, PromptDto prompt)
    {
        Assert.Contains(nameof(ChooseTargetsCommand), prompt.ExpectedKinds);
        var treasure = Assert.Single(Treasures(game));
        Assert.Contains(prompt.Candidates!, candidate => candidate.InstanceId == treasure.InstanceId);
        return Answer(game, queue, prompt, new ChooseTargetsCommand([treasure.InstanceId]));
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> queue, PromptDto prompt)
    {
        var trigger = Assert.IsType<TriggeredAbility>(game.LiveStack.Top);
        Assert.Same(Assert.Single(Treasures(game)), Assert.Single(Assert.Single(trigger.ChosenTargets)));
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, queue, prompt, new PassPriorityCommand());

        Assert.Equal(2, Treasures(game).Count());
        Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken && card.HasSubtype(CardSubtype.Clue));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static IEnumerable<Permanent> Treasures(GameFacade game) => game.Alice.Zones.Battlefield.CardsView
        .OfType<Permanent>().Where(card => card.IsToken && card.HasSubtype(CardSubtype.Treasure));

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
