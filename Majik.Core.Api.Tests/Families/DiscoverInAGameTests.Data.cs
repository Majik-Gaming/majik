using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DiscoverInAGameTests
{
    private const string DataSource = "Data, Exploring Humanity";
    private const string DataDraw = "Divination";
    private const string DataHit = "Grizzly Bears";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DatasSuspendedDiscoveryReplaysTheSameExilesAndBottomOrder(bool accept)
    {
        const int seed = 4;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = DataDiscoveryGame();
        var liveFlow = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => liveFlow.Writer.TryWrite(prompt));
        var offered = await StartDiscover(live, liveFlow, DataHit, seed, DataDraw);
        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.CurrentlyResolving);
        Assert.Equal(DataSource, Assert.IsAssignableFrom<ICard>(firing.Source).Name);
        var exiles = Refs(live.Alice.Zones.Exile.CardsView);
        var checkpoint = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayFlow = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(checkpoint, DataDiscoveryGame,
            facade => facade.SubscribePrompts(prompt => replayFlow.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await NextPrompt(replayFlow);
        while (replayFlow.Reader.TryRead(out var later)) restored = later;

        Assert.Equal(offered.YesNoView, restored.YesNoView);
        Assert.Equal(exiles, Refs(replay.Alice.Zones.Exile.CardsView));
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
        foreach (var viewer in live.Seats)
        {
            var discovery = live.GetStateFor(viewer.Id)!;
            Assert.Null(discovery.PriorityPlayerId);
            var controller = discovery.Players.Single(player => player.Id == live.Alice.Id);
            Assert.Equal(exiles.Select(card => card.CardId), controller.Exile.Cards.Select(card => card.InstanceId));
        }

        await Finish(live, liveFlow, offered, accept);
        await Finish(replay, replayFlow, restored, accept);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
        Assert.Equal(Refs(live.Alice.Zones.Library.CardsView), Refs(replay.Alice.Zones.Library.CardsView));
        Assert.Equal(NextOrderDraw(live), NextOrderDraw(replay));
        Assert.All(live.Seats, viewer => Assert.All(live.GetStateFor(viewer.Id)!.Players
            .Single(player => player.Id == live.Alice.Id).Library.Cards, card =>
        {
            Assert.Equal(Guid.Empty, card.InstanceId);
            Assert.False(card.IsRevealed);
        }));

        using var forkIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var forkFlow = Channel.CreateUnbounded<PromptDto>();
        using var fork = await GameFacade.FromSnapshot(checkpoint, DataDiscoveryGame,
            facade => facade.SubscribePrompts(prompt => forkFlow.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var forkOffer = await NextPrompt(forkFlow);
        while (forkFlow.Reader.TryRead(out var forkLater)) forkOffer = forkLater;
        await Finish(fork, forkFlow, forkOffer, !accept);
        Assert.NotEqual(Fingerprint(live), Fingerprint(fork));
        Assert.Equal(Refs(live.Alice.Zones.Library.CardsView), Refs(fork.Alice.Zones.Library.CardsView));

        static async Task Finish(GameFacade facade, Channel<PromptDto> flow, PromptDto prompt, bool cast)
        {
            var card = facade.Alice.Zones.Exile.CardsView[^1];
            var response = await Answer(facade, flow, prompt, new ChooseYesNoCommand(cast));
            Assert.Contains(nameof(PassPriorityCommand), response.ExpectedKinds);
            Assert.Equal(cast ? ZoneType.Stack : ZoneType.Hand, card.Zone);
            Assert.Equal(3, facade.Alice.CardsDrawnThisTurn);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConcedingPlayerLosesDatasDiscoveryBeforeOrDuringTheOffer(bool during)
    {
        using var game = DataDiscoveryGame();
        var flow = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(prompt => flow.Writer.TryWrite(prompt));
        var completed = new List<KeywordActionEvent>();
        game.EventBus.Subscribe<KeywordActionEvent>(completed.Add);
        await StartDiscover(game, flow, DataHit, seed: 4, sourceName: DataDraw, finished: during ? null : _ =>
            game.LiveStack.Top is TriggeredAbility { Source: ICard { Name: DataSource } });

        await game.ConcedeAsync(game.Alice.Id).WaitAsync(HangGuard.Bound);
        var next = await NextPrompt(flow);
        Assert.True(game.Alice.HasLost);
        Assert.NotEqual(game.Alice.Id, next.PlayerId);
        Assert.DoesNotContain(game.LiveStack.GetAll(), entry => entry.Controller == game.Alice);
        Assert.Empty(game.Alice.Zones.Exile.CardsView);
        Assert.Empty(completed);
    }

    private static GameFacade DataDiscoveryGame()
    {
        string[] library = ["Forest", "Mountain", "Plains", "Island", "Swamp", "Wastes", "Forest", "Mountain",
            "Plains", "Island", "Swamp", "Wastes", "Forest", "Mountain", "Plains", "Island", DataHit, DataHit, DataHit];
        var table = LiveTable.Create(new Seat(Hand: [DataDraw], Battlefield: [DataSource, "Island", "Island", "Island"],
            Library: library, Wastes: 0), new Seat(), new Seat(), new Seat());
        table.KeepOpeningHands = true;
        return table.Facade;
    }
}
