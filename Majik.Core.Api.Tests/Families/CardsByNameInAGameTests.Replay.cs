using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CardsByNameInAGameTests
{
    [Fact]
    public async Task ReplayKeepsTheAnnouncedMaximumWhenOneOwnersCardsLeaveTheGame()
    {
        const string name = "Aether Burst";

        static LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6289));
            return LiveTable.Create(
                new Seat(Hand: [name], Graveyard: [name], Battlefield: ["Island", "Island", "Ornithopter"]),
                new Seat(Battlefield: ["Grizzly Bears"]),
                new Seat(Graveyard: [name], Battlefield: ["Hill Giant"]),
                new Seat());
        }

        var table = Position();
        using var live = table.Facade;
        table.KeepOpeningHands = true;
        var card = table.In(table.Alice, ZoneType.Hand, name);
        var yours = table.In(table.Alice, ZoneType.Battlefield, "Ornithopter");
        var bobs = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var carols = table.In(table.Carol, ZoneType.Battlefield, "Hill Giant");
        var targets = new[] { yours.InstanceId, bobs.InstanceId, carols.InstanceId };
        table.TargetAnswer = prompt =>
        {
            Assert.Equal((0, 3), (prompt.TargetsView!.MinTargets, prompt.TargetsView.MaxTargets));
            return new ChooseTargetsCommand(targets);
        };
        GameSnapshot? saved = null;
        table.Observe = prompt =>
        {
            if (saved is null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && card.Zone == ZoneType.Stack)
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
        };

        await table.RunAsync(table.InMain(() => card.Zone == ZoneType.Hand ? LiveTable.Cast(card) : null));
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.Contains(carols, table.Carol.Zones.Hand.GetCards());

        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var spell = Assert.IsType<Spell>(replay.LiveStack.Top);
        var replayedYours = Assert.Single(replay.Alice.Zones.Battlefield.GetCards(), c => c.Name == yours.Name);
        var replayedBobs = Assert.Single(replay.Bob.Zones.Battlefield.GetCards(), c => c.Name == bobs.Name);
        Assert.Equal(3, Assert.Single(spell.RetargetRequests!)!.MaxTargets);
        Assert.Equal(new[] { yours.Name, bobs.Name, carols.Name },
            spell.ChosenTargets.OfType<Majik.Core.Cards.ICard>().Select(target => target.Name));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var resolved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        replay.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Stack && move.ToZone == ZoneType.Graveyard
                && ReferenceEquals(move.ArrivedCard, spell.Card))
                resolved.TrySetResult();
        });
        await replay.ConcedeAsync(replay.Seats[2].Id).WaitAsync(HangGuard.Bound);
        Assert.True(replay.Seats[2].HasLost);
        Assert.Equal(3, Assert.Single(spell.RetargetRequests!)!.MaxTargets);

        Assert.True(spell.IsTargetLegal(0));
        Assert.True(spell.IsTargetLegal(1));
        Assert.False(spell.IsTargetLegal(2));

        for (var i = 0; i < replay.Seats.Count && replay.LiveStack.Count > 0; i++)
        {
            while (!replay.Seats.Any(seat => replay.RemoteAgentOf(seat.Id).HasPending))
                await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            var answering = replay.Seats.Single(seat => replay.RemoteAgentOf(seat.Id).HasPending);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = answering.Id }).WaitAsync(HangGuard.Bound);
        }
        await resolved.Task.WaitAsync(HangGuard.Bound);
        Assert.Empty(replay.LiveStack.GetAll());
        Assert.Equal(ZoneType.Hand, replayedYours.Zone);
        Assert.Equal(ZoneType.Hand, replayedBobs.Zone);
    }
}
