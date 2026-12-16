using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 509.1b, as the item's test list asks (the numbers are the plan's): the pair rule across the changes a game makes to the
/// attacker, the blocker and the seats between attack and blocks. Each case runs in a real game or a real prompt, and each
/// has a twin that fails when the rule is read at the wrong time or from the wrong object.
/// </summary>
[Trait("Category", "Guard")]
public sealed class BlockingPairCasesInAGameTests
{
    private static Permanent Put(TestGame game, Player player, string name) => (Permanent)game.Place(player, name);

    private static BlockPlan Block(Permanent attacker, params Permanent[] blockers) =>
        new([.. blockers.Select(b => new BlockerDeclaration(b, attacker))]);

    private static int ForbiddingRules(TestGame game) =>
        game.Services.Effects.RegisteredEffects.Count(e => DefinedEffects.RuleOf(e) is Layers.RuleChange.ForbidsBlock);

    // ------------------------------------------------------------------------------------------------------------------
    // 8. CR 613.1f, 509.1b: lost abilities before blocks free the block; after blocks nothing changes.
    // ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task AbilitiesLostBeforeBlocksLetBearsBlockTheChampion()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var steel = Table.Of(game).Put("Steel Leaf Champion");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var blocking = new List<bool>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(steel, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(bears, steel)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.False(BlockingPairInAGameTests.Accepts(game, steel, bears), "the printed rule holds until the ability is lost");
            game.Services.Effects.Register(AbilityEffects.LoseAll(steel));
            Assert.True(BlockingPairInAGameTests.Allowed(game, steel, bears), "judge and offer both let it block now");
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            blocking.Add(game.Game.Combat!.IsBlocking(bears));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal([true], blocking);
    }

    [Fact]
    public async Task AbilitiesLostAfterBlocksChangeNothingAboutTheBlock()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var steel = Table.Of(game).Put("Steel Leaf Champion");
        var giant = Put(game, game.Bob, "Hill Giant");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var blocking = new List<(bool Giant, bool Bears)>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(steel, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(giant, steel)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.Services.Effects.Register(AbilityEffects.LoseAll(steel));
            blocking.Add((game.Game.Combat!.IsBlocking(giant), game.Game.Combat!.IsBlocking(bears)));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal([(true, false)], blocking);
    }

    // ------------------------------------------------------------------------------------------------------------------
    // 10. CR 707.2: a creature that becomes a copy has the rule while it is one, and not after.
    // ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ACreatureThatBecomesACopyHasTheRestrictionOnlyWhileItIsOne()
    {
        using var game = new TestGame();
        var beast = Put(game, game.Bob, "Questing Beast");
        var bears = Put(game, game.Alice, "Grizzly Bears");
        var small = Put(game, game.Bob, "Grizzly Bears");
        var big = Put(game, game.Bob, "Hill Giant");
        Assert.True(BlockingPairInAGameTests.Allowed(game, bears, small));
        var copy = CopyEffects.RegisterCopy(game.Services.Effects, bears, beast);
        Assert.False(BlockingPairInAGameTests.Allowed(game, bears, small));
        Assert.True(BlockingPairInAGameTests.Allowed(game, bears, big));
        Assert.Equal(2, ForbiddingRules(game)); // the Beast's own and the copy's
        game.Services.Effects.Unregister(copy);
        Assert.True(BlockingPairInAGameTests.Allowed(game, bears, small), "it stopped being a copy");
    }

    // ------------------------------------------------------------------------------------------------------------------
    // 19. CR 509.1c: a blocker that must block each attacker is required only where the restriction lets it.
    // ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void ABlockerThatMustBlockEachAttackerIsRequiredOnlyToBlockWhatItMay()
    {
        using var game = new TestGame();
        var steel = Put(game, game.Alice, "Steel Leaf Champion");
        var giantAttacker = Put(game, game.Alice, "Hill Giant");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(RuleEffects.BlockEachAttackerThisTurn(bears));
        var request = BlockingRestrictionInAGameTests.Request(game, game.Bob, steel, giantAttacker);

        Assert.Equal(1, request.RequirementsToObey); // two attackers, one of them a pair the rule forbids: one requirement counts
        Assert.Null(request.Check(Block(giantAttacker, bears)));
        Assert.NotNull(request.Check(BlockPlan.None));
        Assert.NotNull(request.Check(Block(steel, bears)));
        Assert.NotNull(request.Check(new BlockPlan([new(bears, steel), new(bears, giantAttacker)])));
        Assert.Equal([giantAttacker], request.Repair(BlockPlan.None).Blockers.Select(d => d.Attacker));
    }

    // ------------------------------------------------------------------------------------------------------------------
    // 20. CR 509.1b, 613.4: "can't block creatures with power 2 or greater" reads the attacker as it is when blockers are declared.
    // ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task AnAttackerPumpedBeforeBlocksIsOneTheOrcsMayNotBlock()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var memnite = Table.Of(game).Put("Memnite");
        var orcs = Put(game, game.Bob, "Ironclaw Orcs");
        var blocking = new List<bool>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(memnite, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.True(BlockingPairInAGameTests.Allowed(game, memnite, orcs), "power 1: the Orcs may block it");
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(memnite, 1, 0));
            Assert.False(BlockingPairInAGameTests.Allowed(game, memnite, orcs), "power 2: they may not");
            return PriorityAction.Pass;
        });
        game.Script(game.Bob).QueueBlockers(BlockPlan.None);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            blocking.Add(game.Game.Combat!.IsBlocking(orcs));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal([false], blocking);
    }

    [Fact]
    public async Task AnAttackerPumpedAfterBlocksIsStillBlockedByTheOrcs()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var memnite = Table.Of(game).Put("Memnite");
        var orcs = Put(game, game.Bob, "Ironclaw Orcs");
        var blocking = new List<bool>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(memnite, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(orcs, memnite)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(memnite, 1, 0));
            Assert.False(BlockingPairInAGameTests.Accepts(game, memnite, orcs), "a new declaration would be refused now");
            blocking.Add(game.Game.Combat!.IsBlocking(orcs));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Equal([true], blocking);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    // ------------------------------------------------------------------------------------------------------------------
    // 23. CR 701.54c, 509.1b: the Ring-bearer, by the Ring's own designation, not by a hand-registered rule.
    // ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheRingBearerTheRingTemptsIsNotBlockedByGreaterPowerAndItsFreedWhenTheDesignationMoves()
    {
        using var game = new TestGame();
        var bearer = Put(game, game.Alice, "Grizzly Bears");
        var other = Put(game, game.Alice, "Hill Giant");
        var equal = Put(game, game.Bob, "Grizzly Bears");
        var greater = Put(game, game.Bob, "Hill Giant");
        var effects = game.Services.Effects;
        Assert.True(BlockingPairInAGameTests.Allowed(game, bearer, greater), "before the Ring tempts, there is no rule");

        game.Alice.TheRingTemptsYou(bearer);
        Assert.True(game.Alice.Ring!.IsRingBearer(bearer));
        Assert.False(BlockingPairInAGameTests.Allowed(game, bearer, greater));
        Assert.True(BlockingPairInAGameTests.Allowed(game, bearer, equal), "equal power is not greater");

        // An animated land is judged by the power it has: the bearer is 2, so a power-1 land may block and a power-3 land may not.
        var land = Put(game, game.Bob, "Forest");
        effects.Register(TypeEffects.AddType(land, Cards.Types.CardType.Creature));
        effects.Register(PtEffects.AnimatedBasePt(land, 1, 1, untilEndOfTurn: false));
        Assert.True(BlockingPairInAGameTests.Allowed(game, bearer, land));
        effects.Register(PtEffects.AnimatedPump(land, 2, 0));
        Assert.False(BlockingPairInAGameTests.Allowed(game, bearer, land));

        // CR 701.54a: the designation is on one creature; tempted again onto another, the first is free and the second is not.
        game.Alice.TheRingTemptsYou(other);
        Assert.True(BlockingPairInAGameTests.Allowed(game, bearer, greater), "no longer the Ring-bearer");
        Assert.True(BlockingPairInAGameTests.Allowed(game, other, greater), "equal power");
        Assert.False(BlockingPairInAGameTests.Allowed(game, other, Put(game, game.Bob, "Serra Angel")));
        Assert.Equal(1, ForbiddingRules(game));
    }

    // ------------------------------------------------------------------------------------------------------------------
    // 24, 25. CR 802.4, 800.4a: three seats, attackers sent at two defenders, in a real prompt.
    // ------------------------------------------------------------------------------------------------------------------

    private static LiveTable ThreeSeats() => LiveTable.Create(
        new Seat(Battlefield: ["Steel Leaf Champion", "Juggernaut"]),
        new Seat(Battlefield: ["Grizzly Bears", "Hill Giant", "Wall of Stone"]),
        new Seat(Battlefield: ["Grizzly Bears", "Hill Giant", "Wall of Stone"]));

    private static async Task<PromptDto> Until(GameFacade game, ChannelReader<PromptDto> prompts, Func<PromptDto, bool> done)
    {
        while (true)
        {
            var prompt = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (done(prompt)) return prompt;
            if (game.Seats.Any(seat => seat.Id == prompt.PlayerId && seat.HasLost)) continue;
            await Submit(game, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        }
    }

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static Dictionary<string, Guid> Mine(Player player) =>
        player.Zones.Battlefield.GetCards().GroupBy(c => c.Name).ToDictionary(g => g.Key, g => g.First().InstanceId);

    [Fact]
    public async Task EachOfTwoDefendersIsOfferedOnlyTheLegalPairsOfTheAttackerSentAtIt()
    {
        var table = ThreeSeats();
        var game = table.Facade;
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => queue.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(7));
        var attacks = await Until(game, queue.Reader, p => p.AttackOptions is not null);
        var mine = Mine(game.Alice);
        var bob = Mine(game.Bob);
        var carol = Mine(game.Seats[2]);
        // Steel Leaf Champion (can't be blocked by power 2 or less) at Bob; Juggernaut (can't be blocked by Walls) at Carol.
        await Submit(game, attacks, new DeclareAttackersCommand([new(mine["Steel Leaf Champion"], game.Bob.Id), new(mine["Juggernaut"], game.Seats[2].Id)]));

        // The defenders are asked one after the other, in turn order from the attacker.
        var forBob = await Until(game, queue.Reader, p => p.BlockOptions is not null);
        Assert.Equal(game.Bob.Id, forBob.PlayerId);
        Assert.Equal([mine["Steel Leaf Champion"]], forBob.AttackerIds);
        Assert.Equal([(bob["Hill Giant"], mine["Steel Leaf Champion"])], Pairs(forBob));
        // A pair that is legal for the other seat's attacker is not this seat's to declare.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Submit(game, forBob, new DeclareBlockersCommand([new(bob["Grizzly Bears"], mine["Steel Leaf Champion"])])));
        await Submit(game, forBob, new DeclareBlockersCommand([new(bob["Hill Giant"], mine["Steel Leaf Champion"])]));

        var forCarol = await Until(game, queue.Reader, p => p.BlockOptions is not null);
        Assert.Equal(game.Seats[2].Id, forCarol.PlayerId);
        Assert.Equal([mine["Juggernaut"]], forCarol.AttackerIds);
        Assert.Equal(
            new[] { (carol["Grizzly Bears"], mine["Juggernaut"]), (carol["Hill Giant"], mine["Juggernaut"]) }.OrderBy(p => p.Item1),
            Pairs(forCarol).OrderBy(p => p.Item1));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Submit(game, forCarol, new DeclareBlockersCommand([new(carol["Wall of Stone"], mine["Juggernaut"])])));
        Assert.Empty(table.Problems);

        static (Guid, Guid)[] Pairs(PromptDto prompt) =>
            [.. prompt.BlockOptions!.SelectMany(o => o.AttackerIds.Select(a => (o.BlockerId, a)))];
    }

    // CR 800.4a: the attacker's controller leaves the game between attack and blocks; nothing stale is asked or kept.
    [Fact]
    public async Task WhenTheAttackersControllerConcedesNoDefenderIsAskedAndNoRuleIsKept()
    {
        var table = ThreeSeats();
        var game = table.Facade;
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => queue.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(7));
        var attacks = await Until(game, queue.Reader, p => p.AttackOptions is not null);
        var mine = Mine(game.Alice);
        await Submit(game, attacks, new DeclareAttackersCommand([new(mine["Steel Leaf Champion"], game.Bob.Id), new(mine["Juggernaut"], game.Seats[2].Id)]));
        Assert.Contains(game.Game.Services.Effects.RegisteredEffects, e => DefinedEffects.RuleOf(e) is Layers.RuleChange.ForbidsBlock);

        await game.ConcedeAsync(game.Alice.Id).WaitAsync(HangGuard.Bound);
        var next = await Until(game, queue.Reader, p => p.PlayerId == game.Bob.Id && p.AttackOptions is not null);
        Assert.NotNull(next);
        Assert.Equal(game.Bob.Id, game.ActivePlayerId);
        Assert.DoesNotContain(game.Game.Services.Effects.RegisteredEffects, e => DefinedEffects.RuleOf(e) is Layers.RuleChange.ForbidsBlock);
        Assert.Empty(table.Problems);
    }

    // ------------------------------------------------------------------------------------------------------------------
    // 27. CR 603.6a, 611.3a: two restricted attackers return together; each has its own rule, once.
    // ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TwoRestrictedAttackersReturnedTogetherEachHaveTheirRuleOnce()
    {
        using var game = new TestGame();
        var first = Put(game, game.Alice, "Steel Leaf Champion");
        var second = Put(game, game.Alice, "Steel Leaf Champion");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var giant = Put(game, game.Bob, "Hill Giant");
        game.Leave(first, ZoneType.Graveyard);
        game.Leave(second, ZoneType.Graveyard);
        Assert.Equal(0, ForbiddingRules(game));

        game.Services.Zones.MoveCardsTo([new ZoneMove(first, ZoneType.Battlefield, game.Alice), new ZoneMove(second, ZoneType.Battlefield, game.Alice)]);

        Assert.Equal(2, ForbiddingRules(game));
        foreach (var attacker in new[] { first, second })
        {
            Assert.False(BlockingPairInAGameTests.Allowed(game, attacker, bears));
            Assert.True(BlockingPairInAGameTests.Allowed(game, attacker, giant));
        }
    }

    // ------------------------------------------------------------------------------------------------------------------
    // 28. CR 614.12, 707.2: an object that enters as a copy has the rules of what it copies, and nothing of what it was.
    // ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task ACreatureThatEntersAsACopyHasTheRuleOfWhatItCopies()
    {
        using var game = new TestGame();
        var donor = Put(game, game.Bob, "Steel Leaf Champion");
        var plain = Put(game, game.Bob, "Grizzly Bears");
        var blocker = Put(game, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueFromPile(donor);
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        Assert.Equal("Steel Leaf Champion", game.Services.Effects.Compute(clone).Name);
        Assert.False(BlockingPairInAGameTests.Allowed(game, clone, Put(game, game.Bob, "Wall of Stone")));
        Assert.True(BlockingPairInAGameTests.Allowed(game, clone, Put(game, game.Bob, "Hill Giant")));
        Assert.Equal(2, ForbiddingRules(game));
        Assert.True(BlockingPairInAGameTests.Allowed(game, plain, blocker), "the donor's rule restricts the donor, not every creature");

        var second = new TestGame();
        using (second)
        {
            var bearsDonor = Put(second, second.Bob, "Grizzly Bears");
            second.Script(second.Alice).QueueFromPile(bearsDonor);
            var copyOfBears = (Permanent)await second.EnterAsync(second.Alice, "Clone");
            Assert.Equal(0, ForbiddingRules(second));
            Assert.True(BlockingPairInAGameTests.Allowed(second, copyOfBears, Put(second, second.Bob, "Wall of Stone")));
        }
    }

    // ------------------------------------------------------------------------------------------------------------------
    // 29. Engine: a simulation fork before blocks answers as the game does, and a change in the fork leaves the game alone.
    // ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AChangeInASimulationForkLeavesTheRealGameUntouched()
    {
        using var game = new TestGame();
        var steel = Put(game, game.Alice, "Steel Leaf Champion");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var giant = Put(game, game.Bob, "Hill Giant");
        var fork = GameStateCloner.Clone(game.Players);
        var forkSteel = (Permanent)fork.CardMap[steel.InstanceId];
        var forkBears = (Permanent)fork.CardMap[bears.InstanceId];
        var forkGiant = (Permanent)fork.CardMap[giant.InstanceId];
        Assert.False(BlockLegality.CanBlock(forkBears, forkSteel, out _));
        Assert.True(BlockLegality.CanBlock(forkGiant, forkSteel, out _));

        forkBears.ActiveEffects!.Register(PtEffects.PumpUntilEndOfTurn(forkBears, 1, 1));
        forkSteel.ActiveEffects!.Register(AbilityEffects.LoseAll(forkSteel));
        Assert.True(BlockLegality.CanBlock(forkBears, forkSteel, out _), "in the fork the creature may block now");

        Assert.False(BlockingPairInAGameTests.Allowed(game, steel, bears), "the real game did not change");
        Assert.Equal(2, bears.GetEffectivePower());
        Assert.Equal(1, ForbiddingRules(game));
    }

    // ------------------------------------------------------------------------------------------------------------------
    // 30. Engine: the refusal of an illegal pair names the rule, changes no state, and is the same after a replay.
    // ------------------------------------------------------------------------------------------------------------------

    private const int Seed = 6138;

    private static GameFacade Position(bool staticGroup) => LiveTable.Create(
        new Seat(Battlefield: staticGroup ? ["Magistrate's Veto", "Hill Giant"] : ["Steel Leaf Champion"]),
        new Seat(Battlefield: [staticGroup ? "Merfolk of the Pearl Trident" : "Grizzly Bears", "Hill Giant"])).Facade;

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnIllegalPairSubmittedAsACommandIsRefusedAndAReplayRefusesItTheSame(bool staticGroup)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var original = Position(staticGroup);
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => queue.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var attacks = await Until(original, queue.Reader, p => p.AttackOptions is not null);
        var attacker = original.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Single().InstanceId;
        await Submit(original, attacks, new DeclareAttackersCommand([new(attacker, original.Bob.Id)]));
        var blocks = await Until(original, queue.Reader, p => p.BlockOptions is not null);
        var refused = original.Bob.Zones.Battlefield.GetCards().Single(c => c.Name != "Hill Giant").InstanceId;
        var giant = original.Bob.Zones.Battlefield.GetCards().Single(c => c.Name == "Hill Giant").InstanceId;
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;

        var before = Fingerprint(original);
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Submit(original, blocks, new DeclareBlockersCommand([new(refused, attacker)])));
        if (!staticGroup)
        {
            Assert.Contains("Steel Leaf Champion can't be blocked by a creature that has power 2 or less", refusal.Message);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(refusal.Message, @"\(CR 509\.1b\)"));
        }
        Assert.Equal(before, Fingerprint(original));
        Assert.Equal(saved.Log.Count, original.SaveSnapshot().Log.Count);
        Assert.Null(original.Game.Combat!.BlockingCreatures().FirstOrDefault());

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayQueue = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(staticGroup),
            onFacadeCreated: f => f.SubscribePrompts(p => replayQueue.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto replayBlocks;
        do
        {
            replayBlocks = await replayQueue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        } while (replayBlocks.BlockOptions is null);
        var replayRefusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Submit(replay, replayBlocks, new DeclareBlockersCommand([new(refused, attacker)])));
        Assert.Equal(refusal.Message, replayRefusal.Message);
        Assert.Equal(Fingerprint(original), Fingerprint(replay));

        await Submit(original, blocks, new DeclareBlockersCommand([new(giant, attacker)]));
        await Submit(replay, replayBlocks, new DeclareBlockersCommand([new(giant, attacker)]));
        Assert.Equal(Fingerprint(original), Fingerprint(replay));
    }

    // ------------------------------------------------------------------------------------------------------------------
    // The refusal in words: whose rule, what it reads, one citation, and nothing a player could not see.
    // ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheRefusalNamesTheRuleItsSourceAndTheThresholdAndHidesAFaceDownCreature()
    {
        using var game = new TestGame();
        var steel = Put(game, game.Alice, "Steel Leaf Champion");
        var bears = Put(game, game.Bob, "Grizzly Bears");
        var orcs = Put(game, game.Bob, "Ironclaw Orcs");
        var memnite = Put(game, game.Alice, "Memnite");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(memnite, 1, 0));

        var attackerSide = BlockingRestrictionInAGameTests.Request(game, game.Bob, steel).Check(Block(steel, bears))!;
        Assert.Contains("Grizzly Bears can't block Steel Leaf Champion", attackerSide);
        Assert.Contains("Steel Leaf Champion can't be blocked by a creature that has power 2 or less", attackerSide);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(attackerSide, @"\(CR 509\.1b\)"));

        var blockerSide = BlockingRestrictionInAGameTests.Request(game, game.Bob, memnite).Check(Block(memnite, orcs))!;
        Assert.Contains("Ironclaw Orcs can't block a creature that has power 2 or greater", blockerSide);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(blockerSide, @"\(CR 509\.1b\)"));

        // The reason the judge of a single pair gives carries the citation once too.
        Assert.False(BlockLegality.CanBlock(bears, steel, out var pairReason, game.Services.Effects));
        Assert.Contains("Steel Leaf Champion can't be blocked by a creature that has power 2 or less", pairReason);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(pairReason, @"\(CR 509\.1b\)"));

        bears.MarkFaceDown();
        var hidden = BlockingRestrictionInAGameTests.Request(game, game.Bob, steel).Check(Block(steel, bears))!;
        Assert.Contains("a face-down creature", hidden);
        Assert.DoesNotContain("Grizzly Bears", hidden);
    }
}
