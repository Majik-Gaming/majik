using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalDiscardDrawInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavedConsentReplaysAtThePrivateDiscardPrompt(bool reunion)
    {
        var name = reunion ? Reunion : "Grizzly Bears";
        GameFacade Position() => LiveTable.Create(new Seat(
            Hand: [name, "Plains", "Swamp"],
            Battlefield: reunion ? ["Mountain", "Wastes"] : [Monument, "Forest", "Wastes"]), new Seat()).Facade;

        using var stop = new CancellationTokenSource(HangGuard.Bound);
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await original.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(12), ct: stop.Token).WaitAsync(stop.Token);
        var spell = original.Alice.Zones.Hand.CardsView.Single(card => card.Name == name);
        var accepted = 0;
        while (true)
        {
            var prompt = await prompts.Reader.ReadAsync(stop.Token);
            if (prompt.ChoiceView is not null && prompt.ExpectedKinds.Contains(nameof(ChoiceCommand))) break;
            GameCommand command;
            if (prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true)
                command = LiveTable.Cast(spell);
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)))
            {
                Assert.Equal(original.Alice.Id, prompt.PlayerId);
                Assert.Contains("discard a card", prompt.YesNoView!.Question, StringComparison.OrdinalIgnoreCase);
                accepted++;
                command = new ChooseYesNoCommand(true);
            }
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else if (prompt.ExpectedKinds.Contains(nameof(MulliganCommand)))
                command = new MulliganCommand(true);
            else
                command = new PassPriorityCommand();
            await original.SubmitAsync(command with { PlayerId = prompt.PlayerId }, stop.Token).WaitAsync(stop.Token);
        }

        Assert.Equal(1, accepted);
        var saved = original.SaveSnapshot();
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var restored = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt)), stop.Token).WaitAsync(stop.Token);
        var discardPrompt = await replayPrompts.Reader.ReadAsync(stop.Token);
        while (replayPrompts.Reader.TryRead(out var later)) discardPrompt = later;
        Assert.Equal(restored.Alice.Id, discardPrompt.PlayerId);
        var pick = Assert.Single(restored.Alice.Zones.Hand.CardsView, card => card.Name == "Swamp");
        Assert.Contains(discardPrompt.ChoiceOptions!, option => option.Id == pick.InstanceId);
        Assert.DoesNotContain(restored.GetStateFor(restored.Bob.Id)!.Players.Single(seat => seat.Id == restored.Alice.Id)
            .Hand.Cards, card => card.Name == "Swamp" || card.InstanceId == pick.InstanceId);

        var drawn = restored.Alice.Zones.Library.CardsView.Take(reunion ? 2 : 1).ToArray();
        await restored.SubmitAsync(new ChoiceCommand(discardPrompt.ChoiceView!.Kind, [pick.InstanceId])
            { PlayerId = restored.Alice.Id }, stop.Token).WaitAsync(stop.Token);
        while ((await replayPrompts.Reader.ReadAsync(stop.Token)).LegalActions is null) { }
        Assert.Contains(pick, restored.Alice.Zones.Graveyard.CardsView);
        Assert.All(drawn, card => Assert.Contains(card, restored.Alice.Zones.Hand.CardsView));
        Assert.Single(restored.Log.Actions, entry => entry.Command is ChooseYesNoCommand { Answer: true });
    }
}
