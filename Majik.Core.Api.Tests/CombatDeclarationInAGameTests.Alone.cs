using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public partial class CombatDeclarationInAGameTests
{
    [Theory]
    [InlineData("Bonded Horncrest")]
    [InlineData("Craven Hulk")]
    [InlineData("Ember Beast")]
    [InlineData("Jackal Familiar")]
    [InlineData("Loyal Pegasus")]
    [InlineData("Mogg Flunkies")]
    public async Task PrintedCompanionRestriction_RefusesTheLoneBlockAndCommitsTwo(string name)
    {
        var (table, run) = await Play(
            new Seat(Battlefield: ["Grizzly Bears", "Hill Giant"]),
            new Seat(Battlefield: [name, "Craw Wurm"]),
            t => Attack(t, "Grizzly Bears", "Hill Giant"), null,
            t => [Pair(t, name, "Grizzly Bears")],
            t => [Pair(t, name, "Grizzly Bears"), Pair(t, "Craw Wurm", "Hill Giant")]);
        using var game = table.Facade;
        Assert.Empty(run.Problems);
        Assert.Contains("can't block alone", Assert.Single(run.Refusals));
        var restricted = Assert.Single(run.BlockPrompt!.BlockOptions!, o => o.CantBlockAlone);
        Assert.True(restricted.CantBlockAlone);
        Assert.Equal(0, run.BlockPrompt.RequirementsToObey);
        Assert.Equal(20, table.Bob.LifeTotal);
    }

    [Theory]
    [InlineData("Bonded Horncrest")]
    [InlineData("Ember Beast")]
    [InlineData("Jackal Familiar")]
    [InlineData("Loyal Pegasus")]
    [InlineData("Mogg Flunkies")]
    public async Task PrintedCompanionRestriction_RefusesTheLoneAttackAndCommitsTwo(string name)
    {
        var (table, run) = await Play(
            new Seat(Battlefield: [name, "Grizzly Bears"]), new Seat(),
            t => Attack(t, name), t => Attack(t, name, "Grizzly Bears"));
        using var game = table.Facade;
        Assert.Empty(run.Problems);
        Assert.Contains("can't attack alone", Assert.Single(run.Refusals));
        var option = Assert.Single(run.AttackPrompt!.AttackOptions!, o => o.AttackerId == Id(table, table.Alice, name));
        Assert.True(option.CantAttackAlone);
        Assert.Equal(18 - ((Permanent)table.In(table.Alice, ZoneType.Battlefield, name)).GetEffectivePower(),
            table.Bob.LifeTotal);
    }

    [Fact]
    public async Task CravenHulkCanAttackAlone()
    {
        var (table, run) = await Play(new Seat(Battlefield: ["Craven Hulk"]), new Seat(),
            t => Attack(t, "Craven Hulk"), null);
        using var game = table.Facade;
        Assert.Empty(run.Problems);
        Assert.Empty(run.Refusals);
        Assert.False(Assert.Single(run.AttackPrompt!.AttackOptions!).CantAttackAlone);
        Assert.Equal(16, table.Bob.LifeTotal);
    }

    [Fact]
    public async Task LoyalPegasusFliesPastTheGroundBlockerWhenAttackingWithCompany()
    {
        var (table, run) = await Play(
            new Seat(Battlefield: ["Loyal Pegasus", "Grizzly Bears"]),
            new Seat(Battlefield: ["Hill Giant"]),
            t => Attack(t, "Loyal Pegasus", "Grizzly Bears"), null,
            t => [Pair(t, "Hill Giant", "Loyal Pegasus")],
            t => [Pair(t, "Hill Giant", "Grizzly Bears")]);
        using var game = table.Facade;
        Assert.Empty(run.Problems);
        Assert.Contains("flying", Assert.Single(run.Refusals));
        Assert.Equal(18, table.Bob.LifeTotal);
    }

    [Fact]
    public async Task SplitAttacksCountTogetherButEachSeatDeclaresItsOwnBlocksOnReplay()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Battlefield: ["Bonded Horncrest", "Hill Giant"]),
            new Seat(Battlefield: ["Craven Hulk"]), new Seat(Battlefield: ["Ember Beast"]));

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6262));
        var table = Position();
        using var game = table.Facade;
        var horncrest = Id(table, table.Alice, "Bonded Horncrest");
        var giant = Id(table, table.Alice, "Hill Giant");
        var hulk = Id(table, table.Bob, "Craven Hulk");
        var beast = Id(table, table.Carol, "Ember Beast");
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => queue.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(6262));

        var attack = await Until(game, queue.Reader, p => p.AttackOptions is not null);
        Assert.True(Assert.Single(attack.AttackOptions!, o => o.AttackerId == horncrest).CantAttackAlone);
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Submit(game, attack, new DeclareAttackersCommand([new(horncrest, table.Bob.Id)])));
        Assert.Contains("can't attack alone", refusal.Message);
        await Submit(game, attack, new DeclareAttackersCommand([new(horncrest, table.Bob.Id), new(giant, table.Carol.Id)]));
        var bob = await Until(game, queue.Reader, p => p.BlockOptions is not null);
        var saved = game.SaveSnapshot();
        var original = await FinishDeclarations(game, queue.Reader, bob);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(6262));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade,
            onFacadeCreated: f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto replayBob;
        do { replayBob = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (replayBob.BlockOptions is null);
        Assert.Equal(original, await FinishDeclarations(replay, replayPrompts.Reader, replayBob));

        async Task<(Guid Bob, Guid Carol)> FinishDeclarations(GameFacade facade, ChannelReader<PromptDto> prompts, PromptDto offer)
        {
            await CheckLocal(offer, hulk, horncrest);
            var carol = await Until(facade, prompts, p => p.BlockOptions is not null);
            await CheckLocal(carol, beast, giant);
            await Until(facade, prompts, p => p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
            return (offer.PlayerId, carol.PlayerId);

            async Task CheckLocal(PromptDto p, Guid blocker, Guid attacker)
            {
                Assert.Equal(attacker, Assert.Single(p.AttackerIds!));
                var option = Assert.Single(p.BlockOptions!);
                Assert.Equal(blocker, option.BlockerId);
                Assert.True(option.CantBlockAlone);
                Assert.Equal(0, p.RequirementsToObey);
                Assert.Null(p.DefaultBlocks);
                var illegal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    Submit(facade, p, new DeclareBlockersCommand([new(blocker, attacker)])));
                Assert.Contains("can't block alone", illegal.Message);
                await Submit(facade, p, new DeclareBlockersCommand([]));
            }
        }

        static Task Submit(GameFacade facade, PromptDto prompt, GameCommand command) =>
            facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Until(GameFacade facade, ChannelReader<PromptDto> prompts, Func<PromptDto, bool> expected)
        {
            while (true)
            {
                var prompt = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (expected(prompt)) return prompt;
                await Submit(facade, prompt, SnapshotReplayTests.NextCommand(facade, prompt));
            }
        }
    }

    private static BlockerDeclarationDto Pair(LiveTable table, string blocker, string attacker) =>
        new(Id(table, table.Bob, blocker), Id(table, table.Alice, attacker));
}
