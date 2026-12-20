using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.AttackPermissionProof;

namespace Majik.Core.Api.Tests.Families;

public sealed class AttackPermissionThisTurnInAGameTests
{
    private static async Task Activate(TestGame game, Permanent wall, string mana = "W", bool resolve = true)
    {
        var controller = wall.Controller!;
        game.AddMana(controller, mana);
        Assert.True(await game.ActivateAsync(controller, Ability(wall)));
        if (resolve) await game.ResolveAsync();
    }

    [Fact]
    public async Task ThePermissionLeavesEveryOtherAttackRestrictionInForce()
    {
        using var game = new TestGame();
        var wall = (Permanent)await game.EnterAsync(game.Alice, "Mirror Wall");
        await Activate(game, wall);
        var plan = Attack(wall, game.Bob);
        Assert.NotNull(Request(game, game.Alice).Check(plan));
        Assert.False(BlockLegality.CanAttack(wall, out var sickness));
        Assert.Contains("summoning sickness", sickness);
        wall.ClearSummoningSickness();
        wall.Tap();
        Assert.NotNull(Request(game, game.Alice).Check(plan));
        Assert.False(BlockLegality.CanAttack(wall, out var tapped));
        Assert.Contains("tapped", tapped);
        wall.Untap();
        var pacifism = game.Place(game.Alice, "Pacifism", ZoneType.Hand);
        game.AddMana(game.Alice, "{1}{W}");
        Assert.True(await game.CastAsync(game.Alice, pacifism, wall));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, pacifism.Zone);
        Assert.False(BlockLegality.DefenderStopsAttack(wall));
        Assert.NotNull(Request(game, game.Alice).Check(plan));
    }

    [Fact]
    public async Task LosingAbilitiesTurningFaceDownAndChangingControlKeepThePermissionOnTheObject()
    {
        using var game = new TestGame(carol: new());
        var wall = (Permanent)game.Place(game.Alice, "Mirror Wall");
        await Activate(game, wall);
        var effects = game.Services.Effects;
        var loss = AbilityEffects.LoseAll(wall);
        effects.Register(loss);
        Assert.False(CombatAbilities.HasDefender(wall));
        Assert.Null(Request(game, game.Alice).Check(Attack(wall, game.Bob)));
        var defender = AbilityEffects.Grant(wall, "Defender");
        effects.Register(defender);
        Assert.True(CombatAbilities.HasDefender(wall));
        Assert.False(BlockLegality.DefenderStopsAttack(wall));
        effects.Unregister(loss);
        effects.Unregister(defender);
        wall.MarkFaceDown();
        Assert.Null(Request(game, game.Alice).Check(Attack(wall, game.Bob)));
        wall.TurnFaceUp();
        Assert.True(CombatAbilities.HasDefender(wall));

        var gain = ControlEffects.Gain(wall, game.Bob);
        effects.Register(gain);
        Assert.Same(game.Bob, wall.Controller);
        Assert.False(BlockLegality.DefenderStopsAttack(wall));
        effects.Unregister(gain);
        wall.ClearSummoningSickness();
        Assert.Null(Request(game, game.Alice).Check(Attack(wall, game.Bob)));
    }

    [Fact]
    public async Task CopiesCanUseTheAbilityAndDoNotCopyThePermissionOrItsUsedLimit()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, "Walking Wall");
        await Activate(game, original, "{3}");
        var copy = TokenFactory.CreateCopies(original, game.Alice, 1, game.Services.Zones).Single();
        Assert.True(BlockLegality.DefenderStopsAttack(copy));
        Assert.Equal(0, copy.GetEffectivePower());
        await Activate(game, copy, "{3}");
        Assert.False(BlockLegality.DefenderStopsAttack(copy));
        game.AddMana(game.Alice, "{3}");
        Assert.False(await game.ActivateAsync(game.Alice, Ability(copy)));
        Assert.False(await game.ActivateAsync(game.Alice, Ability(original)));
        game.Place(game.Alice, "Forest", ZoneType.Library);
        await game.RunTurnAsync(game.Alice);
        Assert.True(BlockLegality.DefenderStopsAttack(copy));
        Assert.Equal(0, copy.GetEffectivePower());
        await Activate(game, copy, "{3}");
        Assert.Equal(3, copy.GetEffectivePower());
    }

    [Fact]
    public async Task BecomingACopyChangesDefenderButKeepsTheResolvedPermission()
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Alice, "Mirror Wall");
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var otherWall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        await Activate(game, wall);
        CopyEffects.RegisterCopy(game.Services.Effects, wall, bear, expiresAtEndOfTurn: true);
        Assert.False(CombatAbilities.HasDefender(wall));
        Assert.Null(Request(game, game.Alice).Check(Attack(wall, game.Bob)));
        CopyEffects.RegisterCopy(game.Services.Effects, wall, otherWall, expiresAtEndOfTurn: true);
        Assert.True(CombatAbilities.HasDefender(wall));
        Assert.Null(Request(game, game.Alice).Check(Attack(wall, game.Bob)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ADepartedSourceGetsNoEffectOnReturn(bool resolveFirst, bool returns)
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Alice, "Wall of Wonder");
        await Activate(game, wall, "{2}{U}{U}", resolveFirst);
        var destination = returns ? ZoneType.Exile : ZoneType.Graveyard;
        game.Leave(wall, destination);
        if (returns) game.Services.Zones.MoveCard(wall, destination, ZoneType.Battlefield);
        await game.ResolveAsync();
        Assert.True(BlockLegality.DefenderStopsAttack(wall));
        if (returns) Assert.Equal(1, wall.GetEffectivePower());
    }

    [Fact]
    public async Task ADepartedTargetGetsNoPermission()
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Bob, "Mirror Wall");
        var source = game.Place(game.Alice, "Grizzly Bears");
        const string line = "{0}: Target creature can attack this turn as though it didn't have defender.";
        var card = new Majik.Core.CardData.CardEntity { Name = source.Name, TypeLine = "Creature", OracleText = line };
        var frame = Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, card, out _)!;
        var ability = frame.Bind(source, game.Alice, line);
        source.AddAbility(ability);
        Assert.True(await game.ActivateAsync(game.Alice, ability, wall));
        game.Leave(wall, ZoneType.Exile);
        game.Services.Zones.MoveCard(wall, ZoneType.Exile, ZoneType.Battlefield);
        await game.ResolveAsync();
        Assert.True(BlockLegality.DefenderStopsAttack(wall));
    }

    [Fact]
    public async Task AGraveyardPickDoesNotRegisterAPermission()
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Bob, "Mirror Wall", ZoneType.Graveyard);
        var source = game.Place(game.Alice, "Grizzly Bears");
        var target = TargetSpec.Target("target creature card in a graveyard");
        var frame = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{0}")), Seq.Of(target),
            new EffectDef.AttackAsThoughNoDefender(new Affected.Target(0)), TimingDef.AnyTime);
        var ability = frame.Bind(source, game.Alice, "{0}: Give the target a defender permission");
        source.AddAbility(ability);
        Assert.True(await game.ActivateAsync(game.Alice, ability, wall));
        await game.ResolveAsync();
        Assert.Empty(game.Services.Effects.RegisteredEffects);
    }

    [Fact]
    public async Task ConcedingRemovesTheUnresolvedAbility()
    {
        using var game = new TestGame(carol: new());
        var wall = (Permanent)game.Place(game.Alice, "Mirror Wall");
        await Activate(game, wall, resolve: false);
        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.Game.SettleConcessionsAsync();
        await game.ResolveAsync();
        Assert.Equal(2, game.Game.PlayersInGame.Count);
        Assert.Equal(0, game.Services.Stack.Count);
        Assert.False(game.Services.Effects.CanIgnoreDefender(wall));
    }

    [Fact]
    public async Task ThePumpCanCauseALethalDamageStateBasedAction()
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Alice, "Wall of Wonder");
        wall.MarkDamage(1);
        await Activate(game, wall, "{2}{U}{U}");
        Assert.Equal(ZoneType.Graveyard, wall.Zone);
        Assert.Empty(Request(game, game.Alice).Eligible);
    }

    [Fact]
    public async Task ItLastsThroughTheEndStepAndBothUsesExpireInCleanup()
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Alice, "Wall of One Thousand Cuts");
        game.SetTurn(game.Bob);
        await Activate(game, wall);
        await Activate(game, wall);
        await game.BeginStepAsync(StepStateType.End);
        Assert.False(BlockLegality.DefenderStopsAttack(wall));
        game.Place(game.Bob, "Forest", ZoneType.Library);
        await game.RunTurnAsync(game.Bob);
        game.SetTurn(game.Alice, turn: 3);
        Assert.True(BlockLegality.DefenderStopsAttack(wall));
    }

    [Fact]
    public async Task LatePermissionWorksInAnAdditionalCombatAndALaterRestrictionKeepsAnAttackerInCombat()
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Alice, "Mirror Wall");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var attacks = game.Record<CreatureAttacksEvent>();
        var script = game.Script(game.Alice);
        script.QueueAttackers(Attack(bear, game.Bob));
        script.QueueAttackers(Attack(wall, game.Bob));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Same(bear, Assert.Single(attacks).Attacker);
            AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
            script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
            {
                script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
                {
                    Assert.Same(wall, attacks.Last().Attacker);
                    game.Services.Effects.Register(RuleEffects.Cant(CombatRestriction.CannotAttack, wall));
                    return PriorityAction.Pass;
                });
                return PriorityAction.Pass;
            });
            game.AddMana(game.Alice, "W");
            return new PriorityAction.ActivateAbility(Ability(wall), []);
        });

        await game.RunTurnAsync(game.Alice);
        Assert.Equal([bear, wall], attacks.Select(a => a.Attacker));
        Assert.Equal(15, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task ADefenderPutOntoTheBattlefieldAttackingDealsDamageWithoutThePermission()
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var wall = (Permanent)game.Place(game.Alice, "Mirror Wall", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var script = game.Script(game.Alice);
        script.QueueAttackers(Attack(bear, game.Bob));
        var attacks = game.Record<CreatureAttacksEvent>();
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.PushSpell(game.Alice, new Instant("Put a creature attacking", "{0}"),
                new Effect("Put a creature attacking", async context => await EntersAttacking.PutAsync(context, wall,
                    () => game.Services.Zones.MoveCard(wall, ZoneType.Hand, ZoneType.Battlefield, game.Alice), defender: game.Bob)));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.Same(bear, Assert.Single(attacks).Attacker);
        Assert.Equal(15, game.Bob.LifeTotal);
        Assert.True(BlockLegality.DefenderStopsAttack(wall));
    }

    [Fact]
    public async Task APermissionInAForkAndItsForkCanExpireIndependently()
    {
        using var game = new TestGame();
        var wall = (Permanent)game.Place(game.Alice, "Mirror Wall");
        await Activate(game, wall);
        var fork = GameStateCloner.Clone(game.Players);
        var first = (Permanent)fork.CardMap[wall.InstanceId];
        var nested = GameStateCloner.Clone(fork.Players);
        var second = (Permanent)nested.CardMap[first.InstanceId];
        Assert.False(BlockLegality.DefenderStopsAttack(first));
        Assert.False(BlockLegality.DefenderStopsAttack(second));
        nested.Effects!.ExpireEndOfTurn();
        Assert.True(BlockLegality.DefenderStopsAttack(second));
        Assert.False(BlockLegality.DefenderStopsAttack(first));
        Assert.False(BlockLegality.DefenderStopsAttack(wall));
    }

    [Fact]
    public async Task TheSavedAttackPromptOffersTheSameWallAfterReplay()
    {
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(6283));
        var activationSent = false;
        PromptDto attack;
        while (true)
        {
            var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (prompt.AttackOptions is not null)
            {
                attack = prompt;
                break;
            }
            var command = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(original, prompt);
            if (!activationSent && prompt.LegalActions?.ActivatableAbilities.FirstOrDefault() is { } offer)
            {
                command = new ActivateAbilityCommand(offer.PermanentInstanceId, offer.AbilityId);
                activationSent = true;
            }
            await original.SubmitAsync(command with { PlayerId = prompt.PlayerId });
        }

        Assert.True(activationSent);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
        using var restored = await GameFacade.FromSnapshot(snapshot, Position, onFacadeCreated: facade =>
            facade.SubscribePrompts(prompt => restoredPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        PromptDto replayed;
        do { replayed = await restoredPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (replayed.AttackOptions is null);
        var originalWall = Assert.Single(attack.AttackOptions!);
        var replayedWall = Assert.Single(replayed.AttackOptions!);
        Assert.Equal(originalWall.AttackerId, replayedWall.AttackerId);
        Assert.Equal(originalWall.DefenderIds, replayedWall.DefenderIds);
        Assert.Equal("Mirror Wall", restored.Alice.Zones.Battlefield.GetCards().Single(c => c.InstanceId == replayedWall.AttackerId).Name);

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6283));
            return LiveTable.Create(new Seat(Battlefield: ["Mirror Wall", "Plains"]), new Seat()).Facade;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheOfferJudgeRepairAndBotsAgreeAcrossOpponentsAndPlaneswalkers(bool fourSeats)
    {
        using var game = new TestGame(carol: new(), dave: fourSeats ? new() : null);
        var wall = (Permanent)game.Place(game.Alice, "Wall of One Thousand Cuts");
        var walker = (Permanent)game.Place(game.Bob, "Jace Beleren");
        var foes = game.Players.Skip(1).Cast<object>().Append(walker);
        game.Services.AttackRestrictions.Register(new AttackRequirement((attacker, _) => ReferenceEquals(attacker, wall)));
        Assert.Empty(Request(game, game.Alice).MustAttack);
        await Activate(game, wall);
        game.SetTurn(game.Alice, StepStateType.DeclareAttackers);
        var request = Request(game, game.Alice);
        Assert.Equal(wall, Assert.Single(request.MustAttack));
        foreach (var foe in foes) Assert.Null(request.Check(Attack(wall, foe)));
        Assert.Equal(wall, Assert.Single(request.Repair(CombatPlan.None).Attackers).Attacker);
        foreach (var strategy in new[] { "heuristic", "mcts" })
        {
            var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: strategy, RandomSeed: 6283,
                MaxMctsIterations: 4));
            var plan = await bot.DeclareAttackersAsync(game.Context().Declaring(request), request.Eligible).WaitAsync(HangGuard.Bound);
            Assert.Null(request.Check(plan));
            Assert.Equal(wall, Assert.Single(plan.Attackers).Attacker);
        }
    }
}
