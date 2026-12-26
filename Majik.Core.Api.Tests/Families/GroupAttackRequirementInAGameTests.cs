using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "Plays selected combat scenarios and three whole cards")]
public sealed partial class GroupAttackRequirementInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnglerTurtleRequiresBothOpposingCreaturesAndLeavesItsOwnSideFree(int seats)
    {
        var table = Table(seats, new(Battlefield: ["Grizzly Bears", "Hill Giant"]),
            new(Battlefield: ["Angler Turtle", "Memnite"]));
        using var game = table.Facade;
        var bears = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId;
        var giant = table.In(table.Alice, ZoneType.Battlefield, "Hill Giant").InstanceId;
        var sawAlice = false;
        var sawBob = false;
        await Play(table, 2, async prompt =>
        {
            if (prompt.AttackOptions is null) return false;
            if (prompt.PlayerId == table.Alice.Id)
            {
                sawAlice = true;
                Assert.Contains("508.1d", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    Submit(table, prompt, new DeclareAttackersCommand([])))).Message);
                Assert.Contains("508.1d", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    Submit(table, prompt, new DeclareAttackersCommand([new(bears, table.Bob.Id)])))).Message);
                Assert.Equal(2, prompt.RequirementsToObey);
                Assert.Equal(2, prompt.AttackOptions.Count);
                Assert.All(prompt.AttackOptions, option =>
                {
                    Assert.True(option.MustAttack);
                    Assert.Equal(Enumerable.Repeat(1, option.DefenderIds.Count), option.RequirementsByDefender!);
                });
                await Submit(table, prompt, new DeclareAttackersCommand([new(bears, table.Bob.Id), new(giant, game.Seats[^1].Id)]));
                return true;
            }

            Assert.Equal(table.Bob.Id, prompt.PlayerId);
            sawBob = true;
            Assert.Equal(0, prompt.RequirementsToObey);
            Assert.All(prompt.AttackOptions, option => Assert.False(option.MustAttack));
            await Submit(table, prompt, new DeclareAttackersCommand([]));
            return true;
        });
        Assert.True(sawAlice);
        Assert.True(sawBob);
        Assert.Equal(seats == 2 ? 15 : 18, table.Bob.LifeTotal);
        if (seats == 4) Assert.Equal(17, game.Seats[^1].LifeTotal);
    }

    private static LiveTable Table(int seats, Seat alice, Seat bob) =>
        seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new(), new());

    private static async Task Play(LiveTable table, int turns, Func<PromptDto, Task<bool>> answer)
    {
        var game = table.Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: turns, rng: new GameRandom(125));
        var finished = game.FullGameTask!;
        while (!finished.IsCompleted)
        {
            var next = prompts.Reader.ReadAsync().AsTask();
            if (await Task.WhenAny(finished, next).WaitAsync(HangGuard.Bound) == finished) break;
            var prompt = await next;
            if (!await answer(prompt))
                await Submit(table, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        }
        await finished.WaitAsync(HangGuard.Bound);
    }

    private static async Task Submit(LiveTable table, PromptDto prompt, GameCommand command) =>
        await table.Facade.SubmitAsync(command with { PlayerId = prompt.PlayerId });
}
