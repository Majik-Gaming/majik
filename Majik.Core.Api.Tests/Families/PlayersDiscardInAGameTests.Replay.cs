using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PlayersDiscardInAGameTests
{
    [Fact]
    public async Task AReplayOfTheSecondPlayersQuestionKeepsTheFirstChoicePrivateUntilTheBatch()
    {
        const int seed = 17;
        static GameFacade Table() => LiveTable.Create(
            new Seat(Hand: ["Delirium Skeins", "Plains", "Swamp", "Lightning Bolt"], Battlefield: ["Swamp", "Swamp", "Swamp"]),
            new Seat(Hand: ["Forest", "Forest", "Forest", "Forest"]),
            new Seat(Hand: ["Island", "Island", "Island", "Island"]),
            new Seat(Hand: ["Mountain", "Mountain", "Mountain", "Mountain"])).Facade;

        using var stop = new CancellationTokenSource(HangGuard.Bound);
        using var original = Table();
        var channel = Channel.CreateUnbounded<PromptDto>();
        using var watch = original.SubscribePrompts(prompt => channel.Writer.TryWrite(prompt));
        await original.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(seed), ct: stop.Token).WaitAsync(stop.Token);
        var spell = original.Alice.Zones.Hand.CardsView.Single(card => card.Name == "Delirium Skeins");
        string[] choices = ["Plains", "Swamp", "Lightning Bolt"];
        var chosen = 0;
        PromptDto prompt;
        while (true)
        {
            prompt = await channel.Reader.ReadAsync(stop.Token);
            GameCommand command;
            if (DiscardChoiceInAGameTests.IsDiscardQuestion(prompt))
            {
                if (prompt.PlayerId == original.Bob.Id) break;
                Assert.Equal(original.Alice.Id, prompt.PlayerId);
                var name = choices[chosen++];
                var pick = Assert.Single(prompt.Candidates!, card => card.Name == name).InstanceId;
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
        var replayedPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(original.SaveSnapshot(), Table,
            game => game.SubscribePrompts(p => replayedPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(stop.Token);
        prompt = await replayedPrompts.Reader.ReadAsync(stop.Token);
        while (replayedPrompts.Reader.TryRead(out var later)) prompt = later;
        Assert.Equal(replay.Bob.Id, prompt.PlayerId);
        var chosenCards = choices.Select(name =>
            Assert.Single(replay.Alice.Zones.Hand.CardsView, card => card.Name == name).InstanceId).ToArray();
        var view = replay.GetStateFor(replay.Bob.Id)!.Players.Single(seat => seat.Id == replay.Alice.Id);
        Assert.DoesNotContain(view.Hand.Cards, card => chosenCards.Contains(card.InstanceId));
        var discarded = new List<DiscardedEvent>();
        replay.EventBus.Subscribe<DiscardedEvent>(discarded.Add);

        while (DiscardChoiceInAGameTests.IsDiscardQuestion(prompt))
        {
            Assert.DoesNotContain(prompt.Candidates!, card => chosenCards.Contains(card.InstanceId));
            await replay.SubmitAsync(new ChoiceCommand(prompt.ChoiceView!.Kind, [prompt.Candidates![0].InstanceId])
                { PlayerId = prompt.PlayerId }, stop.Token).WaitAsync(stop.Token);
            prompt = await replayedPrompts.Reader.ReadAsync(stop.Token);
        }

        Assert.Equal(12, discarded.Count);
        Assert.Single(discarded.Select(item => item.Together).Distinct());
        Assert.All(chosenCards, pick => Assert.Contains(discarded, item => item.Card.InstanceId == pick));
    }
}
