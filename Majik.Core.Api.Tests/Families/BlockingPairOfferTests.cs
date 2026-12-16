using Majik.Core.Effects;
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
/// CR 509.1b, in a real game on seeded boards: the pairs a declare-blockers prompt offers are the pairs the printed pair rules
/// allow (a table written from the printed words and the creatures' printed powers, not from the judge), and a declaration
/// is accepted exactly when the prompt's own fields say it is legal. The attackers carry "can't be blocked by", "except by"
/// and "less power" lines; the blockers carry "can't block".
/// </summary>
[Trait("Category", "Guard")]
public sealed class BlockingPairOfferTests
{
    private sealed record Facts(int Power, bool Flying = false, bool Wall = false, bool OnlyFlyers = false, bool Wolf = false,
        bool NoSmallBlockers = false, bool NoWalls = false, bool OnlyFlyingBlockers = false, bool NoBigAttackers = false);

    // Printed powers: Wandering Wolf's rule reads its own power at the time, so it carries none here.
    private static readonly Dictionary<string, Facts> Cards = new()
    {
        ["Steel Leaf Champion"] = new(5, NoSmallBlockers: true),
        ["Juggernaut"] = new(5, NoWalls: true),
        ["Silhana Ledgewalker"] = new(1, OnlyFlyingBlockers: true),
        ["Wandering Wolf"] = new(-1, Wolf: true),
        ["Ironclaw Orcs"] = new(2, NoBigAttackers: true),
        ["Grizzly Bears"] = new(2),
        ["Hill Giant"] = new(3),
        ["Wall of Stone"] = new(0, Wall: true),
        ["Serra Angel"] = new(4, Flying: true),
        ["Welkin Tern"] = new(2, Flying: true, OnlyFlyers: true),
        ["Memnite"] = new(1),
    };

    private static readonly string[] Names = [.. Cards.Keys];

    private static bool Allowed(Permanent blocker, Permanent attacker)
    {
        var b = Cards[blocker.Name];
        var a = Cards[attacker.Name];
        var attackerPower = a.Wolf ? attacker.GetEffectivePower() : a.Power;
        var blockerPower = b.Wolf ? blocker.GetEffectivePower() : b.Power;
        return (!a.Flying || b.Flying)                                       // 702.9b (nothing here has reach)
            && (!b.OnlyFlyers || a.Flying)                                   // 509.1b
            && !(b.NoBigAttackers && attackerPower >= 2)                     // 509.1b
            && !(a.NoSmallBlockers && blockerPower <= 2)                     // 509.1b
            && !(a.NoWalls && b.Wall)                                        // 509.1b
            && !(a.OnlyFlyingBlockers && !b.Flying)                          // 509.1b
            && !(a.Wolf && blockerPower < attackerPower);                    // 509.1b
    }

    [Fact]
    public async Task ThePromptOffersExactlyTheBlocksThePrintedPairRulesAllow()
    {
        int offered = 0, withheld = 0, accepted = 0, refused = 0, boardsWithARequirement = 0;
        for (var seed = 0; seed < 24; seed++)
        {
            var random = new GameRandom(6138 + seed);
            var mine = Pick(random, 5);
            var theirs = Pick(random, 5);
            var table = LiveTable.Create(
                new Seat(Battlefield: [.. mine.Select(i => Names[i])]),
                new Seat(Battlefield: [.. theirs.Select(i => Names[i])]));
            using var game = table.Facade;

            // A lure ("all creatures able to block it do") on about half of the attackers: the prompt's required maximum is
            // checked below against a count over every declaration the table allows.
            var lured = Creatures(game.Alice).Where(_ => random.Next(2) == 0).ToList();
            foreach (var creature in lured)
                game.Game.Services.Effects.Register(AbilityEffects.Grant(creature, "MustBeBlockedByAllAble"));

            var (prompt, attackers) = await BlockPrompt(game);
            var blockers = Creatures(game.Bob);
            var offer = prompt.BlockOptions!.SelectMany(o => o.AttackerIds.Select(a => (o.BlockerId, a))).ToHashSet();
            var effects = game.Game.Services.Effects;
            var request = new BlockRequest(game.Bob, attackers, CombatDeclarationRules.EligibleBlockers(game.Bob, effects),
                effects, game.Game.Services.AttackRestrictions);
            foreach (var (blocker, attacker) in blockers.SelectMany(b => attackers.Select(a => (Blocker: b, Attacker: a))))
            {
                var legal = Allowed(blocker, attacker);
                var what = $"seed {seed}: {blocker.Name} blocks {attacker.Name}";
                Assert.True(legal == offer.Contains((blocker.InstanceId, attacker.InstanceId)), $"{what}: the prompt says {!legal}");
                Assert.True(legal == BlockLegality.CanBlock(blocker, attacker, out _, effects), $"{what}: the judge says {!legal}");
                if (legal) offered++; else withheld++;
            }

            // The most lure requirements any declaration that breaks no pair rule obeys (CR 509.1c), over all of them.
            var maximum = AllDeclarations(blockers, attackers).Where(d => d.All(p => Allowed(p.Blocker, p.Attacker)))
                .Max(d => d.Count(p => lured.Contains(p.Attacker)));
            Assert.Equal(maximum, prompt.RequirementsToObey ?? 0);
            Assert.Equal(lured.Where(attackers.Contains).Select(a => a.InstanceId).Order(),
                prompt.AttackerBlockRules!.Where(r => r.MustBeBlockedByAllAble).Select(r => r.AttackerId).Order());
            if (maximum > 0) boardsWithARequirement++;

            // Whole declarations: each creature blocks one random attacker, or none, legal or not.
            (BlockPlan Plan, bool Legal)[] plans = [.. Enumerable.Range(0, 240).Select(_ => RandomPlan())];
            foreach (var (plan, legal) in plans)
            {
                var reason = request.Check(plan);
                Assert.True(legal == reason is null, $"seed {seed}: {Text(plan)}: the prompt's fields say {legal}, the judge says {reason ?? "legal"}");
                if (legal) accepted++; else refused++;
            }
            Assert.Null(request.Check(HeuristicPlan(game, attackers, request)));

            // The seat itself: an illegal declaration is refused with the prompt still open, then a legal one is taken.
            if (plans.FirstOrDefault(p => !p.Legal).Plan is { } illegal)
                await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(game, prompt, Command(illegal)));
            await Submit(game, prompt, Command(plans.Where(p => p.Legal).Select(p => p.Plan)
                .MaxBy(p => p.Blockers.Count) ?? request.Default));

            Permanent PickFor(Permanent blocker)
            {
                if (OfferedTo(blocker) is { Count: > 0 } offeredTo && random.Next(4) != 0)
                {
                    var id = offeredTo[random.Next(offeredTo.Count)];
                    return attackers.Single(a => a.InstanceId == id);
                }
                return attackers[random.Next(attackers.Count)];
            }

            IReadOnlyList<Guid>? OfferedTo(Permanent blocker) =>
                prompt.BlockOptions!.FirstOrDefault(o => o.BlockerId == blocker.InstanceId)?.AttackerIds;

            (BlockPlan, bool) RandomPlan()
            {
                // Three in four of the declarations a blocker makes are at an attacker it is offered, so that some are legal.
                var declared = blockers.Where(_ => random.Next(4) != 0)
                    .Select(b => new BlockerDeclaration(b, PickFor(b))).ToArray();
                return (new BlockPlan(declared), PromptAllows(prompt, declared));
            }
        }
        Assert.All(new[] { offered, withheld, accepted, refused }, count => Assert.True(count > 100, $"too few cases: {count}"));
        Assert.True(boardsWithARequirement > 6, $"too few boards where a lure binds: {boardsWithARequirement}");
    }

    private static int[] Pick(GameRandom random, int count)
    {
        var left = Enumerable.Range(0, Names.Length).ToList();
        var picked = new int[count];
        for (var i = 0; i < count; i++)
        {
            var at = random.Next(left.Count);
            picked[i] = left[at];
            left.RemoveAt(at);
        }
        return picked;
    }

    /// <summary>The conditions <see cref="PromptDto.BlockOptions"/> documents, read from the prompt alone.</summary>
    private static bool PromptAllows(PromptDto prompt, IReadOnlyList<BlockerDeclaration> plan)
    {
        var options = prompt.BlockOptions!.ToDictionary(o => o.BlockerId);
        if (!plan.All(d => options.TryGetValue(d.Blocker.InstanceId, out var o) && o.AttackerIds.Contains(d.Attacker.InstanceId)))
            return false;
        var rules = prompt.AttackerBlockRules!.ToDictionary(r => r.AttackerId);
        if (plan.GroupBy(d => d.Attacker.InstanceId).Any(g => g.Count() < rules[g.Key].MinBlockers)) return false;
        if (plan.Count == 1 && options[plan[0].Blocker.InstanceId].CantBlockAlone) return false;
        // CR 509.1c: at least the stated number of requirements, one for each blocker on an attacker that must be blocked by all able.
        return plan.Count(d => rules[d.Attacker.InstanceId].MustBeBlockedByAllAble) >= (prompt.RequirementsToObey ?? 0);
    }

    /// <summary>Every declaration of these blockers at these attackers, each blocker at one attacker or none.</summary>
    private static IEnumerable<List<(Permanent Blocker, Permanent Attacker)>> AllDeclarations(
        IReadOnlyList<Permanent> blockers, IReadOnlyList<Permanent> attackers)
    {
        var choice = new int[blockers.Count];
        Array.Fill(choice, -1);
        while (true)
        {
            yield return [.. Enumerable.Range(0, blockers.Count).Where(i => choice[i] >= 0).Select(i => (blockers[i], attackers[choice[i]]))];
            var j = 0;
            while (j < choice.Length && ++choice[j] >= attackers.Count) { choice[j] = -1; j++; }
            if (j == choice.Length) yield break;
        }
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

    private static Permanent[] Creatures(Player player) =>
        [.. player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.IsEffectivelyCreature())];

    private static string Text(BlockPlan plan) =>
        string.Join(", ", plan.Blockers.Select(d => $"{d.Blocker.Name} blocks {d.Attacker.Name}"));

    private static DeclareBlockersCommand Command(BlockPlan plan) =>
        new([.. plan.Blockers.Select(d => new BlockerDeclarationDto(d.Blocker.InstanceId, d.Attacker.InstanceId))]);

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
