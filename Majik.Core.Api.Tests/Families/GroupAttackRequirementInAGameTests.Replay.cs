using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Dtos;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupAttackRequirementInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayingTheDeclarationRetainsTheSameLiveRequirements(int seats)
    {
        using var original = Position();
        var originalPrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => originalPrompts.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(125));

        PromptDto offered;
        while (true)
        {
            offered = await originalPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (offered.AttackOptions is not null) break;
            await original.SubmitAsync(SnapshotReplayTests.NextCommand(original, offered) with { PlayerId = offered.PlayerId });
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: game => game.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (restored.AttackOptions is null);

        Assert.Equal(2, offered.RequirementsToObey);
        Assert.Equal(offered.RequirementsToObey, restored.RequirementsToObey);
        Assert.Equal(offered.AttackOptions.Select(Weights), restored.AttackOptions.Select(Weights));
        Assert.Equal(StateFingerprint.Of(original.Seats, original.LiveStack, original.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));

        GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(125));
            return Table(seats, new(Battlefield: ["Grizzly Bears", "Hill Giant"]),
                new(Battlefield: ["Angler Turtle"])).Facade;
        }

        static string Weights(AttackOptionDto option) =>
            $"{option.AttackerId} {option.MustAttack} {string.Join(',', option.DefenderIds)} {string.Join(',', option.RequirementsByDefender!)}";
    }
}
