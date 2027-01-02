using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PlayersDiscardInAGameTests
{
    [Theory]
    [InlineData("Delirium Skeins", 0, 12)]
    [InlineData("Vicious Rumors", 1, 3)]
    public async Task AReplayOfTheSecondPlayersQuestionKeepsTheFirstChoicePrivateUntilTheBatch(
        string name, int firstSlot, int expectedDiscards)
    {
        const int seed = 17;
        GameFacade Table() => LiveTable.Create(
            new Seat(Hand: [name, "Plains", "Swamp", "Lightning Bolt"], Battlefield: ["Swamp", "Swamp", "Swamp"]),
            new Seat(Hand: ["Forest", "Forest", "Forest", "Fog"]),
            new Seat(Hand: ["Island", "Brainstorm", "Ponder", "Opt"]),
            new Seat(Hand: ["Mountain", "Mountain", "Mountain", "Mountain"])).Facade;

        using var stop = new CancellationTokenSource(HangGuard.Bound);
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var original = Table();
        var channel = Channel.CreateUnbounded<PromptDto>();
        using var watch = original.SubscribePrompts(prompt => channel.Writer.TryWrite(prompt));
        await original.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(seed), ct: stop.Token).WaitAsync(stop.Token);
        var spell = original.Alice.Zones.Hand.CardsView.Single(card => card.Name == name);
        string[] choices = firstSlot == 0 ? ["Plains", "Swamp", "Lightning Bolt"] : ["Fog"];
        var chosen = 0;
        PromptDto prompt;
        while (true)
        {
            prompt = await channel.Reader.ReadAsync(stop.Token);
            GameCommand command;
            if (DiscardChoiceInAGameTests.IsDiscardQuestion(prompt))
            {
                if (prompt.PlayerId == original.Seats[firstSlot + 1].Id) break;
                Assert.Equal(original.Seats[firstSlot].Id, prompt.PlayerId);
                var pickedName = choices[chosen++];
                var pick = Assert.Single(prompt.Candidates!, card => card.Name == pickedName).InstanceId;
                command = new ChoiceCommand(prompt.ChoiceView!.Kind, [pick]);
            }
            else if (prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true)
                command = LiveTable.Cast(spell);
            else if (prompt.ExpectedKinds.Contains(nameof(MulliganCommand)))
                command = new MulliganCommand(true);
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else
                command = new PassPriorityCommand();
            await original.SubmitAsync(command with { PlayerId = prompt.PlayerId }, stop.Token).WaitAsync(stop.Token);
        }

        Assert.Equal(choices.Length, chosen);
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        var expected = await Finish(original, channel.Reader, prompt, fromEnd: false);
        var forks = firstSlot == 0 ? new[] { (false, false) } : new[] { (false, false), (true, false), (false, true) };
        foreach (var (fromEnd, concedes) in forks)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var replayedPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(save, Table,
                game => game.SubscribePrompts(p => replayedPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(stop.Token);
            var restored = await replayedPrompts.Reader.ReadAsync(stop.Token);
            while (replayedPrompts.Reader.TryRead(out var later)) restored = later;
            Assert.Equal((prompt.PlayerId, prompt.Label), (restored.PlayerId, restored.Label));
            Assert.Equal(prompt.Candidates!.Select(card => card.InstanceId),
                restored.Candidates!.Select(card => card.InstanceId));

            var played = await Finish(replay, replayedPrompts.Reader, restored, fromEnd, concedes);
            if (concedes)
            {
                Assert.True(replay.Seats[firstSlot + 1].HasLost);
                Assert.NotEqual(expected.State, played.State);
            }
            else if (fromEnd)
            {
                Assert.NotEqual(expected.State, played.State);
                Assert.NotEqual(expected.Cards[choices.Length], played.Cards[choices.Length]);
            }
            else
            {
                Assert.Equal(expected.State, played.State);
                Assert.Equal(expected.Cards, played.Cards);
            }
        }

        async Task<(string State, Guid[] Cards)> Finish(GameFacade game, ChannelReader<PromptDto> prompts,
            PromptDto question, bool fromEnd, bool concedes = false)
        {
            var chooser = game.Seats[firstSlot];
            var next = game.Seats[firstSlot + 1];
            Assert.Equal(next.Id, question.PlayerId);
            var chosenCards = choices.Select(pickedName =>
                Assert.Single(chooser.Zones.Hand.CardsView, card => card.Name == pickedName).InstanceId).ToArray();
            foreach (var observer in game.Seats.Where(seat => seat != chooser))
            {
                var hand = game.GetStateFor(observer.Id)!.Players.Single(seat => seat.Id == chooser.Id).Hand;
                Assert.DoesNotContain(hand.Cards, card => chosenCards.Contains(card.InstanceId));
            }
            var discarded = new List<DiscardedEvent>();
            game.EventBus.Subscribe<DiscardedEvent>(discarded.Add);
            if (concedes)
            {
                question = await LiveTable.ConcedeAndReadPromptAsync(game, next.Id, prompts);
                Assert.NotEqual(next.Id, question.PlayerId);
            }

            while (DiscardChoiceInAGameTests.IsDiscardQuestion(question))
            {
                Assert.DoesNotContain(question.Candidates!, card => chosenCards.Contains(card.InstanceId));
                var pick = question.Candidates![0];
                if (fromEnd && question.PlayerId == game.Seats[firstSlot + 1].Id)
                    pick = question.Candidates!.Last(card => card.Name != pick.Name);
                await game.SubmitAsync(new ChoiceCommand(question.ChoiceView!.Kind, [pick.InstanceId])
                    { PlayerId = question.PlayerId }, stop.Token).WaitAsync(stop.Token);
                question = await prompts.ReadAsync(stop.Token);
            }

            if (concedes) Assert.DoesNotContain(discarded, item => item.Player == next);
            Assert.Equal(expectedDiscards - (concedes ? 1 : 0), discarded.Count);
            Assert.Single(discarded.Select(item => item.Together).Distinct());
            Assert.All(chosenCards, pick => Assert.Contains(discarded, item => item.Card.InstanceId == pick));
            return (StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true),
                discarded.Select(item => item.Card.InstanceId).ToArray());
        }
    }
}
