using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 509.1a–c — on seeded boards in a real game, the pairs a declare-blockers prompt offers are the pairs the
/// printed cards allow (a table written from the rules, not from the judge), and a declaration is accepted exactly
/// when the prompt's own fields say it is legal.
/// </summary>
[Trait("Category", "Guard")]
public sealed class BlockingRestrictionOfferTests
{
    [Flags]
    private enum Has
    {
        Nothing = 0, Flying = 1, Reach = 2, Unblockable = 4, CantBlock = 8, OnlyFlyers = 16, Shadow = 32, Fear = 64,
        Menace = 128, Islandwalk = 256, NotAlone = 512, BlackOrArtifact = 1024, ProtectionFromBlack = 2048, Black = 4096,
    }

    private static readonly (string Name, Has Has)[] Cards =
    [
        ("Grizzly Bears", Has.Nothing),
        ("Giant Spider", Has.Reach),
        ("Slither Blade", Has.Unblockable),
        ("Phantom Warrior", Has.Unblockable),
        ("Craven Giant", Has.CantBlock),
        ("Bloodghast", Has.CantBlock | Has.BlackOrArtifact | Has.Black),
        ("Changeling Outcast", Has.CantBlock | Has.Unblockable | Has.BlackOrArtifact | Has.Black),
        ("Cloud Elemental", Has.Flying | Has.OnlyFlyers),
        ("Welkin Tern", Has.Flying | Has.OnlyFlyers),
        ("Gloomwidow", Has.Reach | Has.OnlyFlyers),
        ("Dauthi Voidwalker", Has.Shadow | Has.BlackOrArtifact | Has.Black),
        ("Razortooth Rats", Has.Fear | Has.BlackOrArtifact | Has.Black),
        ("Ornithopter", Has.Flying | Has.BlackOrArtifact),
        ("River Boa", Has.Islandwalk),
        ("Boggart Brute", Has.Menace),
        ("Mogg Flunkies", Has.NotAlone),
        ("White Knight", Has.ProtectionFromBlack),
    ];

    private static bool Allowed(Has blocker, Has attacker, bool defenderHasIsland) =>
        !blocker.HasFlag(Has.CantBlock)                                                              // 509.1b
        && !attacker.HasFlag(Has.Unblockable)                                                        // 509.1b
        && (!attacker.HasFlag(Has.Flying) || (blocker & (Has.Flying | Has.Reach)) != 0)              // 702.9b, 702.17b
        && (!blocker.HasFlag(Has.OnlyFlyers) || attacker.HasFlag(Has.Flying))                        // 509.1b
        && blocker.HasFlag(Has.Shadow) == attacker.HasFlag(Has.Shadow)                               // 702.28b
        && (!attacker.HasFlag(Has.Fear) || blocker.HasFlag(Has.BlackOrArtifact))                     // 702.36b
        && (!attacker.HasFlag(Has.Islandwalk) || !defenderHasIsland)                                 // 702.14c
        && (!attacker.HasFlag(Has.ProtectionFromBlack) || !blocker.HasFlag(Has.Black));              // 702.16f

    [Fact]
    public async Task ThePromptOffersExactlyTheBlocksTheJudgeAccepts()
    {
        int offered = 0, withheld = 0, accepted = 0, refused = 0, required = 0;
        for (var seed = 0; seed < 24; seed++)
        {
            var random = new GameRandom(5992 + seed);
            var mine = Pick(random, 5);
            var theirs = Pick(random, 5);
            var island = seed % 2 == 0;
            var table = LiveTable.Create(
                new Seat(Battlefield: [.. mine.Select(i => Cards[i].Name)]),
                new Seat(Battlefield: [.. theirs.Select(i => Cards[i].Name), .. island ? new[] { "Island" } : []]));
            using var game = table.Facade;
            if (seed % 3 == 0)
            {
                var lured = Creatures(game.Alice)[0];
                lured.AddAbility(new KeywordAbility("MustBeBlockedByAllAble", lured, game.Alice));
            }

            var (prompt, attackers) = await BlockPrompt(game);
            var blockers = Creatures(game.Bob);
            var pairs = blockers.SelectMany(b => attackers.Select(a => (Blocker: b, Attacker: a))).ToArray();
            var offer = prompt.BlockOptions!.SelectMany(o => o.AttackerIds.Select(a => (o.BlockerId, a))).ToHashSet();
            var effects = game.Game.Services.Effects;
            var validator = new CombatValidator(effects);
            var request = new BlockRequest(game.Bob, attackers, CombatDeclarationRules.EligibleBlockers(game.Bob, effects),
                effects, game.Game.Services.AttackRestrictions);
            foreach (var (blocker, attacker) in pairs)
            {
                var legal = Allowed(HasOf(blocker), HasOf(attacker), island);
                var what = $"seed {seed}: {blocker.Name} blocks {attacker.Name}";
                Assert.True(legal == offer.Contains((blocker.InstanceId, attacker.InstanceId)), $"{what}: the prompt says {!legal}");
                Assert.True(legal == BlockLegality.CanBlock(blocker, attacker, out _, effects), $"{what}: the judge says {!legal}");
                Assert.True(legal == BlockLegality.CanBlock(blocker, attacker, out _), $"{what}: the bots' call says {!legal}");
                Assert.True(legal == validator.CanBlock(blocker, new Attacker(attacker, game.Bob), game.Bob), $"{what}: the validator says {!legal}");
                if (legal) offered++; else withheld++;
            }

            // Whole declarations: each creature blocks one random attacker, or none, legal or not.
            (BlockPlan Plan, bool Legal)[] plans = [.. Enumerable.Range(0, 60).Select(_ => RandomPlan())];
            foreach (var (plan, legal) in plans)
            {
                var reason = request.Check(plan);
                Assert.True(legal == reason is null, $"seed {seed}: {Text(plan)}: the prompt's fields say {legal}, the judge says {reason ?? "legal"}");
                if (legal) accepted++; else refused++;
            }
            if (prompt.RequirementsToObey > 0) required++;
            Assert.Null(request.Check(HeuristicPlan(game, attackers, request)));

            // The seat itself: an illegal declaration is refused with the prompt still open, then a legal one is taken.
            if (plans.FirstOrDefault(p => !p.Legal).Plan is { } illegal)
                await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(game, prompt, Command(illegal)));
            await Submit(game, prompt, Command(plans.Where(p => p.Legal).Select(p => p.Plan)
                .MaxBy(p => p.Blockers.Count) ?? request.Default));

            (BlockPlan, bool) RandomPlan()
            {
                var declared = blockers.Where(_ => random.Next(2) == 0)
                    .Select(b => new BlockerDeclaration(b, attackers[random.Next(attackers.Count)])).ToArray();
                return (new BlockPlan(declared), PromptAllows(prompt, declared));
            }
        }
        Assert.All(new[] { offered, withheld, accepted, refused }, count => Assert.True(count > 100, $"too few cases: {count}"));
        Assert.True(required > 0, "no board had a requirement");
    }

    /// <summary>The three conditions <see cref="PromptDto.BlockOptions"/> documents, read from the prompt alone.</summary>
    private static bool PromptAllows(PromptDto prompt, IReadOnlyList<BlockerDeclaration> plan)
    {
        var options = prompt.BlockOptions!.ToDictionary(o => o.BlockerId);
        if (!plan.All(d => options.TryGetValue(d.Blocker.InstanceId, out var o) && o.AttackerIds.Contains(d.Attacker.InstanceId)))
            return false;
        var rules = prompt.AttackerBlockRules!.ToDictionary(r => r.AttackerId);
        if (plan.GroupBy(d => d.Attacker.InstanceId).Any(g => g.Count() < rules[g.Key].MinBlockers)) return false;
        if (plan.Count == 1 && options[plan[0].Blocker.InstanceId].CantBlockAlone) return false;
        return plan.Count(d => rules[d.Attacker.InstanceId].MustBeBlockedByAllAble) >= prompt.RequirementsToObey;
    }

    private static BlockPlan HeuristicPlan(GameFacade game, IReadOnlyList<Permanent> attackers, BlockRequest request)
    {
        var raw = HeuristicBotAgent.ProposeBlocks(
            new GameContext(game.Bob, game.Seats, game.Alice, game.Game.TurnNumber, StepStateType.DeclareBlockers, game.LiveStack),
            attackers, request.Eligible);
        Assert.All(raw.Blockers, d => Assert.True(BlockLegality.CanBlock(d.Blocker, d.Attacker, out var why), why));
        return request.Repair(raw);
    }

    private static async Task<(PromptDto Prompt, IReadOnlyList<Permanent> Attackers)> BlockPrompt(GameFacade game)
    {
        var queue = System.Threading.Channels.Channel.CreateUnbounded<PromptDto>();
        game.SubscribePrompts(p => queue.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(1));
        while (true)
        {
            var prompt = await queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (prompt.BlockOptions is not null)
            {
                var byId = Creatures(game.Alice).ToDictionary(c => c.InstanceId);
                return (prompt, [.. prompt.AttackerIds!.Select(id => byId[id])]);
            }
            // Mogg Flunkies can't attack alone, so every creature attacks together.
            await Submit(game, prompt, prompt.AttackOptions is { } attack
                ? new DeclareAttackersCommand([.. attack.Select(o => new AttackerDeclarationDto(o.AttackerId, game.Bob.Id))])
                : SnapshotReplayTests.NextCommand(game, prompt));
        }
    }

    private static int[] Pick(GameRandom random, int count)
    {
        var left = Enumerable.Range(0, Cards.Length).ToList();
        var picked = new int[count];
        for (var i = 0; i < count; i++)
        {
            var at = random.Next(left.Count);
            picked[i] = left[at];
            left.RemoveAt(at);
        }
        return picked;
    }

    private static Has HasOf(Permanent card) => Cards.Single(c => c.Name == card.Name).Has;

    private static Permanent[] Creatures(Player player) =>
        [.. player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.IsEffectivelyCreature())];

    private static string Text(BlockPlan plan) =>
        string.Join(", ", plan.Blockers.Select(d => $"{d.Blocker.Name} blocks {d.Attacker.Name}"));

    private static DeclareBlockersCommand Command(BlockPlan plan) =>
        new([.. plan.Blockers.Select(d => new BlockerDeclarationDto(d.Blocker.InstanceId, d.Attacker.InstanceId))]);

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
