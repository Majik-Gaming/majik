using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MillInstructionInAGameTests
{
    [Fact]
    public async Task ReplayKeepsTheTargetOfAWaitingMill()
    {
        const int seed = 4631;
        const string name = "Cathartic Adept";
        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Battlefield: [name]), new Seat());
            table.KeepOpeningHands = true;
            ((Permanent)table.In(table.Alice, ZoneType.Battlefield, name)).ClearSummoningSickness();
            table.PreferTargets.Add(table.Bob.Id);
            return table;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, name);
        GameSnapshot? saved = null;
        string? fingerprint = null;
        table.Observe = prompt =>
        {
            if (saved is not null || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) || table.StackCount != 1) return;
            saved = live.SaveSnapshot();
            fingerprint = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId,
            Assert.Single(source.Abilities.OfType<ActivatedAbility>()).Id)));
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var restored = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(p => prompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        Assert.Equal(fingerprint, StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount));
        var before = restored.Bob.Zones.Library.Count;
        var current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var later)) current = later;
        while (restored.LiveStack.Count > 0)
        {
            var command = SnapshotReplayTests.NextCommand(restored, current);
            await restored.SubmitAsync(command with { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            current = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }

        Assert.Equal(before - 1, restored.Bob.Zones.Library.Count);
        Assert.Single(restored.Bob.Zones.Graveyard.GetCards());
    }
}
