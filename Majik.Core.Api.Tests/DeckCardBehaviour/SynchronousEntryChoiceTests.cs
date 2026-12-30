using Majik.Core.Api.Commands;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class SynchronousEntryChoiceTests
{
    // CR 614.12. A client answers on another thread while the entry itself waits.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AColorQuestionEndsOnAnswerOrCancellation(bool cancel)
    {
        using var game = new TestGame();
        var player = game.Alice;
        var remote = new RemoteAgent(player);
        game.SetAgent(player, remote);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        remote.PromptRequested += _ => asked.TrySetResult();
        using var stop = new CancellationTokenSource(HangGuard.Bound);
        if (cancel) game.Services.Replacements.AskNow = ask => ask(stop.Token).GetAwaiter().GetResult();

        var move = Task.Run(() => game.Enter(player, "Caged Sun"));
        await Task.WhenAny(asked.Task, move).WaitAsync(HangGuard.Bound);
        if (move.IsCompleted) await move;
        Assert.True(remote.HasPending);
        var payload = remote.PendingPayload!;
        var blue = payload.ChoiceOptions!.Single(option => option.Label == "Blue");
        Assert.Equal(5, payload.ChoiceOptions!.Count);
        if (cancel)
        {
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => move.WaitAsync(HangGuard.Bound));
        }
        else
        {
            remote.Submit(new ChoiceCommand(payload.ChoiceView!.Kind, [blue.Id]) { PlayerId = player.Id });
            var sun = await move.WaitAsync(HangGuard.Bound);
            Assert.Equal(ManaColor.Blue, ColorChoice.CurrentOf((Permanent)sun));
        }
        Assert.False(remote.HasPending);
    }

    [Fact]
    public void ADepartedPlayerNeverGetsTheEntryQuestion()
    {
        using var game = new TestGame(carol: new TestSeat());
        using var scope = game.Game.EnterScope();
        var card = game.Place(game.Bob, "Caged Sun", ZoneType.Hand);
        game.Alice.MarkLost();
        Assert.True(game.Alice.HasLost);
        game.Services.Replacements.AskNow = _ => throw new InvalidOperationException("A departed player was asked.");

        game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice);

        Assert.Equal(ZoneType.Hand, card.Zone); // CR 800.4b
    }
}
