using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class RhonasInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayPreservesThePaidActivationAndItsResolvedPump(int seats)
    {
        const string targetName = "Grizzly Bears";
        LiveTable Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(34890));
            var owner = new Seat(Battlefield: [Rhonas, "Forest", "Plains", "Mountain"]);
            var foe = new Seat(Battlefield: [targetName]);
            return seats == 2 ? LiveTable.Create(owner, foe) : LiveTable.Create(owner, new Seat(), new Seat(), foe);
        }

        var live = Position();
        using var facade = live.Facade;
        var rhonas = (Permanent)live.In(live.Alice, ZoneType.Battlefield, Rhonas);
        var bear = (Permanent)live.In(facade.Seats[^1], ZoneType.Battlefield, targetName);
        live.PreferTargets.Add(bear.InstanceId);
        live.KeepOpeningHands = true;
        var saved = new List<(GameSnapshot Snapshot, string State)>();
        Guid? entryId = null;
        live.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (saved.Count == 0 && facade.LiveStack.Top is StackActivation)
            {
                entryId = facade.LiveStack.TopEntryId;
                CheckPump(bear, false);
                saved.Add((facade.SaveSnapshot(), Fingerprint(facade)));
            }
            else if (saved.Count == 1 && CombatAbilities.HasTrample(bear))
            {
                CheckPump(bear, true);
                saved.Add((facade.SaveSnapshot(), Fingerprint(facade)));
            }
        };
        await live.RunAsync(live.InMain(() => new ActivateAbilityCommand(rhonas.InstanceId, ActivationOf(rhonas).Id)));
        live.Problems.Should().BeEmpty();
        saved.Should().HaveCount(2);

        for (var i = 0; i < saved.Count; i++)
        {
            var (snapshot, state) = saved[i];
            var roundTrip = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
            using var replay = await GameFacade.FromSnapshot(roundTrip, () => Position().Facade).WaitAsync(HangGuard.Bound);
            Fingerprint(replay).Should().Be(state);
            if (i == 1) continue;
            var activation = Assert.IsType<StackActivation>(replay.LiveStack.Top);
            replay.LiveStack.TopEntryId.Should().Be(entryId);
            activation.SourceObject.Should().Be(rhonas.Ref);
            Assert.IsAssignableFrom<Permanent>(Assert.Single(Assert.Single(activation.ChosenTargets))).Ref.Should().Be(bear.Ref);
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            var seat = replay.Seats.Single(player => replay.RemoteAgentOf(player.Id).HasPending).Id;
            while (replay.LiveStack.Count > 0)
            {
                await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat }).WaitAsync(HangGuard.Bound);
                seat = (await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound)).PlayerId;
            }
            Fingerprint(replay).Should().Be(saved[1].State);
        }

        static string Fingerprint(GameFacade facade)
        {
            var bear = facade.Seats[^1].Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == targetName);
            return $"{StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount)}|{bear.GetEffectivePower()}|{CombatAbilities.HasTrample(bear)}";
        }
    }
}
