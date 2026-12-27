using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 508.6 and 601.2f — attack history and its cast discount survive a save after combat.</summary>
public sealed class OpponentsAttackedReplayTests
{
    private const string FastForward = "Fast Forward";

    [Theory]
    [InlineData(2, 1, "{3}{R}")]
    [InlineData(4, 2, "{2}{R}")]
    public async Task ARestoredGameCountsTheOpponentsAttackedThisTurn(int seats, int attacked, string price)
    {
        GameFacade Table()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(5));
            var alice = new Seat(Hand: [FastForward],
                Battlefield: ["Grizzly Bears", "Grizzly Bears", "Mountain", "Wastes", "Wastes", "Wastes", "Wastes"]);
            var opponent = new Seat(Battlefield: ["Grizzly Bears"]);
            return (seats == 2 ? LiveTable.Create(alice, opponent) : LiveTable.Create(alice, opponent, opponent, opponent)).Facade;
        }

        using var original = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(5)).WaitAsync(HangGuard.Bound);

        PromptDto offer;
        string? undiscounted = null;
        while (true)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (original.CurrentPhase == StepStateType.PostCombatMain && prompt.LegalActions is not null)
            {
                offer = prompt;
                break;
            }
            var bears = original.Alice.Zones.Battlefield.GetCards().Where(c => ((Card)c).PrintedName == "Grizzly Bears").ToList();
            GameCommand command = prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                ? new DeclareAttackersCommand(
                  [
                      new AttackerDeclarationDto(bears[0].InstanceId, original.Bob.Id),
                      new AttackerDeclarationDto(bears[1].InstanceId, original.Seats[seats == 2 ? 1 : 2].Id),
                  ])
                : SnapshotReplayTests.NextCommand(original, prompt);
            if (original.CurrentPhase == StepStateType.PreCombatMain && prompt.PlayerId == original.Alice.Id
                && prompt.LegalActions is not null)
                undiscounted = Option(original, prompt).ManaCost;
            await Submit(original, prompt, command);
        }

        Assert.Equal("{4}{R}", undiscounted);
        Assert.Equal(attacked, original.Game.Services.TurnState.OpponentsAttackedThisTurnBy(original.Alice));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var restored = await GameFacade.FromSnapshot(saved, Table,
            onFacadeCreated: game => game.SubscribePrompts(p =>
            {
                if (game.CurrentPhase == StepStateType.PostCombatMain) replayPrompts.Writer.TryWrite(p);
            })).WaitAsync(HangGuard.Bound);
        Assert.Equal(StepStateType.PostCombatMain, restored.CurrentPhase);
        Assert.Equal(attacked, restored.Game.Services.TurnState.OpponentsAttackedThisTurnBy(restored.Alice));
        Assert.Equal(0, restored.Game.Services.TurnState.OpponentsAttackedThisTurnBy(restored.Bob));
        var restoredOffer = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        Assert.Equal(await Finish(original, offer, prompts.Reader), await Finish(restored, restoredOffer, replayPrompts.Reader));

        async Task<string> Finish(GameFacade game, PromptDto prompt, ChannelReader<PromptDto> reader)
        {
            var option = Option(game, prompt);
            Assert.Equal(price, option.ManaCost);
            await Submit(game, prompt, new CastSpellCommand(option.CardInstanceId, [], null, null, option.Id));
            var payment = await reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            Assert.Equal(price, payment.ManaPayment!.TotalCost);
            await Submit(game, payment, new ChooseManaCommand([]));
            prompt = await reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            while (game.LiveStack.Count > 0)
            {
                await Submit(game, prompt, new PassPriorityCommand());
                prompt = await reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            }

            Assert.Equal(5 - attacked, game.Alice.Zones.Battlefield.CardsView.OfType<Land>().Count(land => land.IsTapped));
            Assert.Contains(game.Alice.Zones.Graveyard.CardsView, card => card.InstanceId == option.CardInstanceId);
            Assert.All(game.Seats.Skip(1).SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Creature>()),
                creature => Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(creature)));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static CastOptionDto Option(GameFacade game, PromptDto prompt)
    {
        Assert.NotNull(prompt.LegalActions?.CastOptions);
        return Assert.Single(prompt.LegalActions.CastOptions, option => game.Alice.Zones.Hand.CardsView.Any(
            card => card.InstanceId == option.CardInstanceId && card.Name == FastForward));
    }

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand answer) =>
        game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
