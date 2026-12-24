using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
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

public sealed partial class RainOfRichesInAGameTests
{
    // The turn's Treasure cast is rebuilt by replaying the game: a snapshot taken before the Bear is cast, with Treasure
    // mana floating, casts it to the same cascade.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayReconstructsTheGrantFromTreasureManaAndTheCascade(int seats)
    {
        LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(70311));
            var caster = new Seat(Hand: [Rain, Bear], Battlefield: [.. Enumerable.Repeat("Mountain", 6)],
                Library: [Lions, "Forest", "Plains", "Swamp"]);
            return seats == 2 ? LiveTable.Create(caster, new Seat()) : LiveTable.Create(caster, new Seat(), new Seat(), new Seat());
        }

        var live = Position();
        using var facade = live.Facade;
        var rain = live.In(live.Alice, ZoneType.Hand, Rain);
        var bear = live.In(live.Alice, ZoneType.Hand, Bear);
        live.KeepOpeningHands = true;
        var saves = new List<(GameSnapshot Snapshot, string State)>();
        var step = 0;
        live.Observe = prompt =>
        {
            if (prompt.PlayerId != live.Alice.Id || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (step == 2 && saves.Count == 0 && facade.LiveStack.Count == 0)
                saves.Add((facade.SaveSnapshot(), Fingerprint(facade)));
            else if (saves.Count == 1 && facade.LiveStack.Top is TriggeredAbility { KeywordName: "Cascade" })
                saves.Add((facade.SaveSnapshot(), Fingerprint(facade)));
        };
        await live.RunAsync(_ =>
        {
            if (!live.IsMain || !live.AliceTurn || facade.LiveStack.Count != 0) return null;
            var treasure = live.Alice.Zones.Battlefield.GetCards().FirstOrDefault(card => card.Name == "Treasure Token");
            if (step == 0) { step = 1; return LiveTable.Cast(rain); }
            if (step == 1 && treasure is not null) { step = 2; return new ActivateManaAbilityCommand(treasure.InstanceId, "G"); }
            if (step == 2 && saves.Count == 1) { step = 3; return LiveTable.Cast(bear); }
            return null;
        });
        live.Problems.Should().BeEmpty();
        saves.Should().HaveCount(2);
        live.Alice.Zones.Battlefield.GetCards().Select(card => card.Name).Should().Contain([Rain, Bear, Lions]);

        var roundTrip = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saves[0].Snapshot))!;
        using var replay = await GameFacade.FromSnapshot(roundTrip, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Fingerprint(replay).Should().Be(saves[0].State);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var player = replay.Seats.Single(seat => replay.RemoteAgentOf(seat.Id).HasPending);
        await replay.SubmitAsync(LiveTable.Cast(bear) with { PlayerId = player.Id }).WaitAsync(HangGuard.Bound);
        while (true)
        {
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (!next.ExpectedKinds.Contains(nameof(ChooseManaCommand))) break;
            await replay.SubmitAsync(new ChooseManaCommand([]) { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        replay.LiveStack.Top.Should().BeAssignableTo<TriggeredAbility>().Which.KeywordName.Should().Be("Cascade");
        Fingerprint(replay).Should().Be(saves[1].State);

        static string Fingerprint(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
    }
}
