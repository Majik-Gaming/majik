using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ConditionalGoadPairReplayTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingAfterResolutionReplaysThePrintedPairAndItsAttackRequirement(int seats)
    {
        const int seed = 154;
        var card = EmbeddedCardRepository.Shared.GetByName("Kang, Suspicious Captain")!;
        var reading = new TriggeredLineFamily().Read(card, PrintedLines.Of(card).Single(line => line.Number == 1));
        var frame = TriggeredLineFamily.Frame(Assert.IsType<LineReading>(reading))!;

        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        var sourceId = Assert.Single(live.Alice.Zones.Hand.CardsView).InstanceId;
        var targetId = Assert.Single(live.Bob.Zones.Battlefield.CardsView).InstanceId;
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));

        PromptDto prompt;
        while (true)
        {
            prompt = await Next(livePrompts.Reader);
            if (prompt.PlayerId == live.Bob.Id && prompt.AttackOptions is not null) break;
            var inHand = live.Alice.Zones.Hand.CardsView.SingleOrDefault(card => card.InstanceId == sourceId);
            var command = prompt.TargetsView is not null ? new ChooseTargetsCommand([targetId])
                : inHand is not null && prompt.LegalActions?.CastableCardIds.Contains(sourceId) == true ? LiveTable.Cast(inHand)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, prompt);
            await Submit(live, prompt, command);
        }

        AssertPair(live, prompt);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: table => table.SubscribePrompts(offer => replayPrompts.Writer.TryWrite(offer)))
            .WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await Next(replayPrompts.Reader); }
        while (restored.PlayerId != replay.Bob.Id || restored.AttackOptions is null);
        Assert.Equal(JsonSerializer.Serialize(prompt.AttackOptions), JsonSerializer.Serialize(restored.AttackOptions));
        AssertPair(replay, restored);

        GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var a = new Seat(Battlefield: ["Forest"]);
            var b = new Seat(Battlefield: ["Grizzly Bears"]);
            var game = (seats == 2 ? LiveTable.Create(a, b) : LiveTable.Create(a, b, new Seat(), new Seat())).Facade;
            var captain = DefinitionBuild.Build(CardDefinition.Creature("Fixture Captain", "{G}", 3, 5)
                .WithAbility(frame).Build(), game.Alice);
            StartingPosition.Put(game, game.Alice, captain, ZoneType.Hand);
            return game;
        }

        void AssertPair(GameFacade game, PromptDto offer)
        {
            var state = game.GetStateFor(game.Bob.Id)!;
            var view = state.Players.SelectMany(player => player.Battlefield.Cards).ToArray();
            Assert.Equal([game.Alice.Id], Assert.Single(view, card => card.InstanceId == sourceId).GoaderIds);
            Assert.Equal([game.Alice.Id], Assert.Single(view, card => card.InstanceId == targetId).GoaderIds);
            Assert.True(Assert.Single(offer.AttackOptions!, option => option.AttackerId == targetId).MustAttack);
            Assert.Equal(seats == 2 ? 1 : 2, offer.RequirementsToObey);
        }
    }

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static Task<PromptDto> Next(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
