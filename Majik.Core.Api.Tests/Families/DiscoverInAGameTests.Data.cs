using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DiscoverInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DatasSuspendedDiscoveryReplaysTheSameExilesAndBottomOrder(bool accept)
    {
        const string data = "Data, Exploring Humanity";
        const string draw = "Divination";
        const string hit = "Grizzly Bears";
        const int seed = 4;
        static GameFacade Create()
        {
            string[] library = ["Forest", "Mountain", "Plains", "Island", "Swamp", "Wastes", "Forest", "Mountain",
                "Plains", "Island", "Swamp", "Wastes", "Forest", "Mountain", "Plains", "Island", hit, hit, hit];
            var table = LiveTable.Create(new Seat(Hand: [draw], Battlefield: [data, "Island", "Island", "Island"],
                Library: library, Wastes: 0), new Seat(), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Create();
        var liveFlow = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => liveFlow.Writer.TryWrite(prompt));
        var offered = await StartDiscover(live, liveFlow, hit, seed, draw);
        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.CurrentlyResolving);
        Assert.Equal(data, Assert.IsAssignableFrom<ICard>(firing.Source).Name);
        var exiles = Refs(live.Alice.Zones.Exile.CardsView);
        var checkpoint = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayFlow = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(checkpoint, Create,
            facade => facade.SubscribePrompts(prompt => replayFlow.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await NextPrompt(replayFlow);
        while (replayFlow.Reader.TryRead(out var later)) restored = later;

        Assert.Equal(offered.YesNoView, restored.YesNoView);
        Assert.Equal(exiles, Refs(replay.Alice.Zones.Exile.CardsView));
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        await Finish(live, liveFlow, offered);
        await Finish(replay, replayFlow, restored);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
        Assert.Equal(Refs(live.Alice.Zones.Library.CardsView), Refs(replay.Alice.Zones.Library.CardsView));
        Assert.Equal(NextOrderDraw(live), NextOrderDraw(replay));

        async Task Finish(GameFacade facade, Channel<PromptDto> flow, PromptDto prompt)
        {
            var card = facade.Alice.Zones.Exile.CardsView[^1];
            var response = await Answer(facade, flow, prompt, new ChooseYesNoCommand(accept));
            Assert.Contains(nameof(PassPriorityCommand), response.ExpectedKinds);
            Assert.Equal(accept ? ZoneType.Stack : ZoneType.Hand, card.Zone);
            Assert.Equal(3, facade.Alice.CardsDrawnThisTurn);
        }
    }
}
