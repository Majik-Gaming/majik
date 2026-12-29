using System.Text.Json;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DiscardCastReplayTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReconnectedOwnerGetsTheSameMadnessChoiceAndCanDeclineIt(int seats)
    {
        const int seed = 27;
        const string name = "Basking Rootwalla";
        const string offer = "Cast Basking Rootwalla for Madness {0}";
        var alice = new Seat(Hand: [name, "Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes"]);
        LiveTable Position() => seats == 2 ? LiveTable.Create(alice, new Seat())
            : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var original = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, name);
        table.Seed = seed;
        table.KeepOpeningHands = true;
        table.PreferTargets.Add(card.InstanceId);
        GameSnapshot? save = null;
        PromptDto? originalOffer = null;
        table.Observe = prompt =>
        {
            if (prompt.ModeOptions?.Any(mode => mode.Text == offer) != true) return;
            originalOffer = prompt;
            save = original.SaveSnapshot();
        };
        await table.RunAsync(_ => null, maxTurns: 1);
        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.NotNull(originalOffer);
        Assert.NotNull(save);

        using var restoredIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var pending = new TaskCompletionSource<PromptDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var state = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!;
        using var replay = await GameFacade.FromSnapshot(state, () => Position().Facade,
            facade => facade.SubscribePrompts(prompt =>
            {
                if (prompt.ModeOptions?.Any(mode => mode.Text == offer) == true) pending.TrySetResult(prompt);
            })).WaitAsync(HangGuard.Bound);

        var choice = await pending.Task.WaitAsync(HangGuard.Bound);
        Assert.Equal(replay.Alice.Id, choice.PlayerId);
        Assert.Equal(originalOffer.ModeOptions, choice.ModeOptions);
        var decline = Assert.Single(choice.ModeOptions!, mode => mode.Text == "Don't cast it").Index;
        var buried = new TaskCompletionSource<CardMovedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        replay.EventBus.Subscribe<CardMovedEvent>(moved =>
        {
            if (moved.Card.InstanceId == card.InstanceId && moved.ToZone == ZoneType.Graveyard)
                buried.TrySetResult(moved);
        });
        await replay.SubmitAsync(new ChooseModeCommand(decline) { PlayerId = replay.Alice.Id }).WaitAsync(HangGuard.Bound);

        Assert.Equal(ZoneType.Exile, (await buried.Task.WaitAsync(HangGuard.Bound)).FromZone);
        Assert.Equal(ZoneType.Battlefield, card.Zone);
    }
}
