using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TargetPlayerTokensInAGameTests
{
    [Fact]
    public async Task NestedForksResolveTheSameTwoPlayerSlotsIndependently()
    {
        using var game = Table(4);
        await Cast(game, [Loot, Treasure], [game.Bob], [game.Carol]);
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var nested = SandboxGame.From(fork.State.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            fork.State.Stack, fork.State.TurnState, EmbeddedCardRepository.Shared);

        foreach (var sandbox in new[] { fork, nested })
        {
            sandbox.State.IsComplete.Should().BeTrue();
            using (sandbox.Driver.Open()) await sandbox.Driver.PriorityRoundAsync();
            var players = sandbox.State.Players;
            players[1].Zones.Library.Count.Should().Be(game.Bob.Zones.Library.Count - 2);
            players[2].Zones.Library.Count.Should().Be(game.Carol.Zones.Library.Count);
            var token = players[2].Zones.Battlefield.CardsView.Should().ContainSingle().Which;
            token.Name.Should().Be(PredefinedToken.Treasure.TokenName);
            token.Owner.Should().BeSameAs(players[2]);
            token.Controller.Should().BeSameAs(players[2]);
        }
        AssertTreasure(game, game.Carol, 0);
        game.Services.Stack.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public async Task SavingBetweenTargetsReplaysLootAndCreationAtSeparateSeats()
    {
        const int seed = 56;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Prismari], Battlefield: ["Island", "Mountain", "Forest"]),
            new Seat(), new Seat(), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        GameSnapshot? saved = null;
        var expected = await Finish(game, prompts, await Next(prompts), next => saved = next, firstTargetAlreadyChosen: false);
        Assert.NotNull(saved);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var pending = await Next(repeated);
        while (repeated.Reader.TryRead(out var newer)) pending = newer;
        var actual = await Finish(replay, repeated, pending, _ => { }, firstTargetAlreadyChosen: true);
        actual.Should().Be(expected);
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt,
        Action<GameSnapshot> save, bool firstTargetAlreadyChosen)
    {
        var target = firstTargetAlreadyChosen ? 2 : 1;
        while (!game.LiveStack.IsEmpty || prompt.LegalActions is null
            || game.Alice.Zones.Graveyard.CardsView.All(card => card.Name != Prismari))
        {
            GameCommand command;
            if (prompt.ModeOptions is { Count: 4 })
            {
                var choices = prompt.ChoiceOptions!;
                command = new ChoiceCommand(prompt.ChoiceView!.Kind, [choices[Loot].Id, choices[Treasure].Id]);
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            {
                if (target == 2)
                    save(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!);
                var player = game.Seats[target++];
                prompt.PlayerCandidates.Should().Contain(candidate => candidate.Id == player.Id);
                command = new ChooseTargetsCommand([player.Id]);
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else if (prompt.ExpectedKinds.Contains(nameof(ChoiceCommand)) && prompt.ChoiceView is { } choice)
            {
                prompt.PlayerId.Should().Be(game.Bob.Id);
                var ids = prompt.ChoiceOptions?.Select(option => option.Id)
                    ?? prompt.Candidates!.Select(candidate => candidate.InstanceId);
                command = new ChoiceCommand(choice.Kind, ids.Take(choice.Min).ToArray());
            }
            else if (prompt.PlayerId == game.Alice.Id && game.LiveStack.IsEmpty
                && prompt.LegalActions?.CastOptions?.FirstOrDefault(option => game.Alice.Zones.Hand.CardsView.Any(card => card.InstanceId == option.CardInstanceId
                    && card.Name == Prismari)) is { } cast)
                command = new CastSpellCommand(cast.CardInstanceId, [], null, null, cast.Id);
            else
                command = SnapshotReplayTests.NextCommand(game, prompt);

            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
        }

        game.Bob.Zones.Graveyard.CardsView.Should().HaveCount(2);
        game.Seats[2].Zones.Battlefield.CardsView.Should().ContainSingle()
            .Which.Name.Should().Be(PredefinedToken.Treasure.TokenName);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
