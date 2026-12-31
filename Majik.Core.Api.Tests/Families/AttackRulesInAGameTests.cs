using System.Threading.Channels;
using System.Text.Json;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackRulesInAGameTests
{
    private static readonly ObjectFilter NeedsIsland =
        !ObjectFilter.For(PlayerRef.DefendingPlayer, ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Island)));

    private static void Restrict(Permanent creature, ObjectFilter? when = null) =>
        RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any, when ?? NeedsIsland)
            .Materialize(new FrameBuildContext(creature, 0, creature.Owner!.Game!.Services.Effects));

    private static AttackRequest Request(Player attacker)
    {
        var game = attacker.Game!;
        var effects = game.Services.Effects;
        return new(attacker, CombatDeclarationRules.EligibleAttackers(attacker, game.Players, effects), game.Players,
            effects, game.Services.AttackRestrictions);
    }

    private static CombatPlan Attack(Permanent creature, object defender) => new([new(creature, defender)]);

    [Fact]
    public void ACountWithANestedDefendingPlayerReadIsCheckedForEachOpponent()
    {
        using var game = new TestGame(carol: new());
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Island");
        // Count Alice's creatures only if the proposed defender controls an Island.
        var two = ObjectFilter.YouControlAtLeast(2, ObjectFilter.Is(CardType.Creature) & !NeedsIsland);
        Assert.False(LiveDefinition.Supports(two));
        Restrict(creature, two);
        Assert.Equal([game.Bob, game.Carol], Request(game.Alice).DefendersFor(creature));

        game.Place(game.Alice, "Hill Giant");
        var request = Request(game.Alice);
        Assert.Contains(creature, request.Eligible);
        Assert.Equal([game.Carol], request.DefendersFor(creature));
        Assert.Contains("508.1c", request.Check(Attack(creature, game.Bob)));
        Assert.Null(request.Check(Attack(creature, game.Carol)));

        game.Place(game.Carol, "Island");
        Assert.DoesNotContain(creature, Request(game.Alice).Eligible);
    }

    [Fact]
    public async Task APlaneswalkerUsesItsControllerAndASiegeUsesItsProtector()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Restrict(creature);
        game.Place(game.Alice, "Island");
        game.Place(game.Bob, "Island");
        var bobsWalker = (Permanent)game.Place(game.Bob, "Jace Beleren");
        var carolsWalker = (Permanent)game.Place(game.Carol, "Jace Beleren");
        game.Script(game.Carol).QueueChoice(_ => [game.Bob]);
        var bobsSiege = await game.EnterAsync(game.Carol, "Invasion of Gobakhan");
        game.Script(game.Bob).QueueChoice(_ => [game.Carol]);
        var carolsSiege = await game.EnterAsync(game.Bob, "Invasion of Gobakhan");

        var request = Request(game.Alice);
        Assert.Equal(new object[] { game.Bob, bobsWalker, bobsSiege }, request.DefendersFor(creature));
        foreach (var allowed in new object[] { game.Bob, bobsWalker, bobsSiege })
            Assert.Null(request.Check(Attack(creature, allowed)));
        foreach (var refused in new object[] { game.Carol, game.Players[3], carolsWalker, carolsSiege })
            Assert.Contains("508.1c", request.Check(Attack(creature, refused)));
    }

    [Fact]
    public async Task TheRuleFollowsCopiesAndControlAndIsLostWithAbilities()
    {
        using var game = new TestGame(carol: new());
        var donor = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Test swimmer", "{1}{G}", 2, 2)
                .WithAbility(RuleEffects.StaticForbidsAttack(Selector.Source, AttackedKinds.Any, NeedsIsland)).Build(), game.Alice));
        game.Place(game.Bob, "Island");
        game.Script(game.Alice).QueueFromPile(donor);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        copy.ClearSummoningSickness();

        Assert.Equal([game.Bob], Request(game.Alice).DefendersFor(copy));
        Assert.NotNull(Request(game.Alice).Check(Attack(copy, game.Carol)));
        var loss = AbilityEffects.LoseAll(copy);
        game.Services.Effects.Register(loss);
        Assert.Null(Request(game.Alice).Check(Attack(copy, game.Carol)));
        game.Services.Effects.Unregister(loss);
        Assert.NotNull(Request(game.Alice).Check(Attack(copy, game.Carol)));
        copy.MarkFaceDown();
        Assert.Null(Request(game.Alice).Check(Attack(copy, game.Carol)));
        copy.TurnFaceUp();
        Assert.NotNull(Request(game.Alice).Check(Attack(copy, game.Carol)));

        game.Services.Effects.Register(ControlEffects.Gain(copy, game.Carol));
        copy.ClearSummoningSickness();
        Assert.NotNull(Request(game.Carol).Check(Attack(copy, game.Alice)));
        Assert.Null(Request(game.Carol).Check(Attack(copy, game.Bob)));
    }

    [Fact]
    public async Task AChangeAfterDeclarationAndARestrictedCreatureEnteringAttacking()
    {
        using var game = new TestGame(carol: new());
        var declared = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var entering = (Permanent)game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var island = game.Place(game.Bob, "Island");
        Restrict(declared);
        Restrict(entering);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        Assert.Null(Request(game.Alice).Check(Attack(declared, game.Bob)));
        Assert.NotNull(Request(game.Alice).Check(Attack(declared, game.Carol)));
        game.Script(game.Alice).QueueAttackers(Attack(declared, game.Bob));
        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.PushSpell(game.Alice, new Instant("Change the board after declaring", "{0}"),
                new Effect("Remove the Island and put a creature attacking", async context =>
                {
                    game.Services.Zones.MoveCard(island, ZoneType.Battlefield, ZoneType.Graveyard);
                    await EntersAttacking.PutAsync(context, entering,
                        () => game.Services.Zones.MoveCard(entering, ZoneType.Hand, ZoneType.Battlefield, game.Alice),
                        defender: game.Carol);
                }));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(17, game.Carol.LifeTotal);
        Assert.Same(declared, Assert.Single(attacks).Attacker);
    }

    [Fact]
    public void AResolvedRuleAndPermissionReachTheForkAndExpire()
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Alice, "Wall of Stone");
        var effects = game.Services.Effects;
        Assert.True(BlockLegality.DefenderStopsAttack(wall));
        effects.Register(RuleEffects.AttacksAsThoughNoDefenderThisTurn(wall));
        Assert.True(CombatAbilities.HasDefender(wall));
        Assert.Null(Request(game.Alice).Check(Attack(wall, game.Bob)));
        effects.Register(RuleEffects.ForbidsAttackThisTurn(wall, AttackedKinds.Any, NeedsIsland));
        Assert.Empty(Request(game.Alice).Eligible);
        Assert.Contains("508.1c", Request(game.Alice).Check(Attack(wall, game.Bob)));

        var copy = GameStateCloner.Clone(game.Players);
        var forkWall = (Permanent)copy.CardMap[wall.InstanceId];
        var forkAlice = forkWall.Controller!;
        var forkBob = copy.Players[1];
        Assert.False(BlockLegality.DefenderStopsAttack(forkWall));
        Assert.Empty(Request(forkAlice).Eligible);
        copy.Effects!.ExpireEndOfTurn();
        Assert.True(BlockLegality.DefenderStopsAttack(forkWall));
        Assert.Null(copy.Effects.ForbiddenAttack(forkWall, forkBob));
        Assert.False(BlockLegality.DefenderStopsAttack(wall));
        Assert.NotNull(effects.ForbiddenAttack(wall, game.Bob));
    }

    [Fact]
    public void TheDefendingPlayerFilterRequiresAnOpponentInTheDeclaration()
    {
        Assert.IsType<RuleEffects.BlockPairRule>(RuleEffects.CantBeBlockedBy(Selector.Source, NeedsIsland));
        Assert.Throws<ArgumentException>(() => RuleEffects.StaticAttacksAsThoughNoDefender(Selector.SourceMatching(NeedsIsland)));
    }

    [Fact]
    public void AStaticPermissionLiftsDefenderOnlyWhileItsOwnConditionHolds()
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Alice, "Wall of Stone");
        var effects = game.Services.Effects;
        var permission = RuleEffects.StaticAttacksAsThoughNoDefender(
            Selector.SourceMatching(ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Island))));
        permission.Materialize(new FrameBuildContext(wall, 0, effects));
        Assert.True(BlockLegality.DefenderStopsAttack(wall));
        game.Place(game.Alice, "Island");
        Assert.False(BlockLegality.DefenderStopsAttack(wall));
        Assert.True(CombatAbilities.HasDefender(wall));
        wall.HasSummoningSickness = true;
        Assert.Empty(Request(game.Alice).Eligible);
        wall.ClearSummoningSickness();
        Assert.Null(Request(game.Alice).Check(Attack(wall, game.Bob)));
        effects.Register(RuleEffects.Cant(CombatRestriction.CannotAttack, wall));
        Assert.Empty(Request(game.Alice).Eligible);
    }

    [Fact]
    public async Task BotsAndRepairUseTheOnlyLegalDefender()
    {
        var random = new GameRandom(6278);
        for (var board = 0; board < 200; board++)
        {
            using var game = board % 2 == 0 ? new TestGame(carol: new()) : new TestGame(carol: new(), dave: new());
            var allowed = game.Players[1 + random.Next(game.Players.Count - 1)];
            var attacker = (Permanent)game.Place(game.Alice, board % 2 == 0 ? "Grizzly Bears" : "Hill Giant");
            Restrict(attacker);
            game.Place(allowed, "Island");
            allowed.LoseLife(19);
            foreach (var opponent in game.Players.Where(p => p != game.Alice && p != allowed))
                for (var count = random.Next(4); count > 0; count--) game.Place(opponent, "Ornithopter");
            var request = Request(game.Alice);
            var context = game.Context().Declaring(request);
            var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: board));
            foreach (var plan in new[]
            {
                await bot.DeclareAttackersAsync(context, request.Eligible),
                await new HeuristicBotAgent().DeclareAttackersAsync(context, request.Eligible),
                request.Repair(Attack(attacker, game.Players.First(p => p != game.Alice && p != allowed))),
            })
            {
                Assert.Null(request.Check(plan));
                Assert.Equal(new AttackerDeclaration(attacker, allowed), Assert.Single(plan.Attackers));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchReturnsADeclarationThatTheLiveJudgeAccepts(bool fourSeats)
    {
        using var game = fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame(carol: new());
        var attacker = (Permanent)game.Place(game.Alice, "Juggernaut");
        Restrict(attacker);
        var defender = game.Players[^1];
        game.Place(defender, "Island");
        defender.LoseLife(19);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var request = Request(game.Alice);
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "mcts", RandomSeed: 6278,
            MaxMctsIterations: 4));

        var plan = await bot.DeclareAttackersAsync(game.Context().Declaring(request), request.Eligible).WaitAsync(HangGuard.Bound);

        Assert.Null(request.Check(plan));
        Assert.Equal(new AttackerDeclaration(attacker, defender), Assert.Single(plan.Attackers));
    }

    [Fact]
    public async Task ThePromptIsSkippedWhenTheOnlyCreatureHasNoLegalDefender()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
        using var game = table.Facade;
        Restrict((Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears"));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(6278));
        var finished = game.FullGameTask!;
        while (!finished.IsCompleted)
        {
            var next = prompts.Reader.ReadAsync().AsTask();
            if (await Task.WhenAny(finished, next).WaitAsync(HangGuard.Bound) == finished) break;
            var prompt = await next;
            Assert.Null(prompt.AttackOptions);
            await game.SubmitAsync(SnapshotReplayTests.NextCommand(game, prompt) with { PlayerId = prompt.PlayerId });
        }
        await finished.WaitAsync(HangGuard.Bound);
    }

    [Fact]
    public async Task ReplayOffersTheSameDefendersAtTheSavedPrompt()
    {
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(6278));
        var activated = false;
        PromptDto prompt;
        do
        {
            prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (prompt.AttackOptions is not null) break;
            GameCommand command = SnapshotReplayTests.NextCommand(original, prompt);
            if (!activated && prompt.LegalActions?.ActivatableAbilities.FirstOrDefault() is { } offer)
            {
                activated = true;
                command = new ActivateAbilityCommand(offer.PermanentInstanceId, offer.AbilityId);
            }
            await original.SubmitAsync(command with { PlayerId = prompt.PlayerId });
        } while (prompt.AttackOptions is null);

        Assert.True(activated);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position, onFacadeCreated: f =>
            f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (restored.AttackOptions is null);
        AssertOffer(original, prompt);
        AssertOffer(replay, restored);
        Assert.Equal(Fingerprint(original), Fingerprint(replay));

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6278));
            var table = LiveTable.Create(new Seat(Battlefield: ["Wall of Stone", "Grizzly Bears"]), new Seat(Battlefield: ["Island"]));
            var wall = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Wall of Stone");
            var bears = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
            var effects = table.Facade.Game.Services.Effects;
            Restrict(wall);
            wall.AddAbility(new ActivatedAbility(wall, table.Alice,
                effects: [Fx.Inline("Change the attack rules this turn", () =>
                {
                    effects.Register(RuleEffects.AttacksAsThoughNoDefenderThisTurn(wall));
                    effects.Register(RuleEffects.ForbidsAttackThisTurn(bears, AttackedKinds.Any, ObjectFilter.Any));
                })]));
            return table.Facade;
        }

        static void AssertOffer(GameFacade game, PromptDto prompt)
        {
            var option = Assert.Single(prompt.AttackOptions!);
            Assert.Equal([game.Bob.Id], option.DefenderIds);
            Assert.Equal("Wall of Stone", game.Alice.Zones.Battlefield.GetCards().Single(c => c.InstanceId == option.AttackerId).Name);
        }

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }
}
