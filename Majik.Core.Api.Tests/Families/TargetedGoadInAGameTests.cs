using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class TargetedGoadInAGameTests
{
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = SelfEntryOrAttackGoadPartition.Name;

    private static TriggeredAbilityDef PrintedFrame()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Vengeful Ancestor")!;
        var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(card, PrintedLines.Of(card).Single(line => line.Number == 2)));
        return Assert.IsType<TriggeredAbilityDef>(TriggeredLineFamily.Frame(reading));
    }

    internal static Permanent BuildPrinted(Player owner) => Build(owner, PrintedFrame());

    private static Permanent Build(Player owner, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Goad fixture", "{R}", 3, 3);
        if (frame is not null) definition.WithAbility(frame);
        return (Permanent)DefinitionBuild.Build(definition.Build(), owner);
    }

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task ThePrintedLineAndItsHostileMutations(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
        foreach (var mutation in runner.Mutations(reading).Cast<LineReading>())
            Assert.True(await runner.Kills(reading, mutation), mutation.Parameters);
    }

    [Fact]
    public async Task AttackFiringsCanGoadSelfAndBothSidesAndExpireAtTheGoaderTurn()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = game.Place(game.Alice, Build(game.Alice, PrintedFrame()));
        var yourCreature = game.Place(game.Alice, new Creature("Ally", "", 1, 1));
        var theirCreature = game.Place(game.Bob, new Creature("Opponent", "", 1, 1));
        var choices = game.Record<TargetsChosenEvent>();
        foreach (var target in new[] { source, yourCreature, theirCreature, theirCreature })
        {
            if (source.IsTapped) source.Untap();
            await Declare(game, game.Alice, game.Bob, source);
            game.Script(game.Alice).QueueTargets([target]);
            await game.ResolveAsync();
            Assert.Equal(new[] { game.Alice.Id }, game.Game.GoaderIdsInTurnOrder(target));
            if (ReferenceEquals(target, yourCreature)) yourCreature.Tap();
            LiveAttack.End(game.Alice);
        }
        Assert.Equal(new[] { source, yourCreature, theirCreature, theirCreature },
            choices.Select(choice => Assert.IsAssignableFrom<Permanent>(Assert.IsType<Target>(Assert.Single(choice.Targets)).TargetObject)));

        // CR 508.1d. When the goader is the only opponent, the ordinary attack requirement still applies.
        var request = new AttackRequest(game.Bob, [theirCreature], game.Players,
            game.Services.Effects, game.Services.AttackRestrictions);
        Assert.NotNull(request.Check(new CombatPlan([])));
        Assert.Null(request.Check(new CombatPlan([new(theirCreature, game.Alice)])));
        await game.RunTurnAsync(game.Alice, 3);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(theirCreature));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition, Wording = TargetedGoadEffectFamily.Wording)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task AStolenBearersFiringKeepsItsControllerAndTheDesignationSurvivesTargetTheft()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var target = game.Place(game.Bob, new Creature("Target", "", 2, 2));
        var first = game.Enter(game.Alice, Build(game.Alice, PrintedFrame()));
        game.Script(game.Alice).QueueTargets([target]);
        await game.ResolveAsync();
        game.Leave(first, ZoneType.Exile);

        var stolen = game.Place(game.Alice, Build(game.Alice, PrintedFrame()));
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Carol));
        stolen.ClearSummoningSickness();
        await Declare(game, game.Carol, game.Bob, stolen);
        var waiting = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Triggers.WaitingOrDelayed));
        Assert.Same(game.Carol, waiting.Controller);
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        game.Leave(stolen, ZoneType.Exile);
        game.Script(game.Carol).QueueTargets([target]);
        await Announce(game, game.Carol);
        game.Services.Effects.Register(ControlEffects.Gain(target, game.Alice));
        await game.ResolveAsync();

        Assert.Equal(new[] { game.Alice.Id, game.Carol.Id }, game.Game.GoaderIdsInTurnOrder(target));
        Assert.Same(game.Alice, target.Controller);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(target, game.Bob)]));
        await game.RunTurnAsync(game.Alice, 3);
        Assert.Equal(new[] { game.Carol.Id }, game.Game.GoaderIdsInTurnOrder(target));
        var original = target.Ref;
        game.Leave(target, ZoneType.Exile);
        game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        Assert.NotEqual(original, target.Ref);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(target));
    }

    [Theory]
    [InlineData("blink")]
    [InlineData("leave")]
    [InlineData("type")]
    [InlineData("protection")]
    [InlineData("counter")]
    public async Task AFailedOrCounteredFiringDoesNotGoadOrChooseAgain(string change)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, new Creature("Target", "", 1, 1));
        var other = game.Place(game.Bob, new Creature("Other", "", 1, 1));
        var choices = game.Record<TargetsChosenEvent>();
        game.Enter(game.Alice, Build(game.Alice, PrintedFrame()));
        game.Script(game.Alice).QueueTargets([target]);
        await Announce(game, game.Alice);
        var entry = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(target, Assert.Single(entry.ChosenTargets[0]));
        switch (change)
        {
            case "blink":
                game.Leave(target, ZoneType.Exile);
                game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
                break;
            case "leave":
                game.Leave(target, ZoneType.Graveyard);
                break;
            case "type":
                game.Services.Effects.Register(TypeEffects.NotACreature(target));
                break;
            case "protection":
                target.AddAbility(new ProtectionAbility("red"));
                break;
            case "counter":
                Assert.True(OracleSpellBinder.CounterSpell(game.Services.Stack, entry));
                break;
        }

        await game.ResolveAsync();
        Assert.Single(choices);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(target));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(other));
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [Fact]
    public async Task TheFiringWithNoLegalCreatureTargetNeverReachesTheStack()
    {
        using var game = new TestGame();
        var source = game.Enter(game.Alice, Build(game.Alice, PrintedFrame()));
        var choices = game.Record<TargetsChosenEvent>();
        game.Leave(source, ZoneType.Exile);
        await Announce(game, game.Alice);
        Assert.Empty(choices);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [Fact]
    public async Task EnteringAttackingOnlyTriggersEntry()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, Build(game.Alice, PrintedFrame()), ZoneType.Hand);
        var attacker = game.Place(game.Alice, new Creature("Attacker", "", 1, 1));
        LiveAttack.Declare(game.Alice, game.Bob, attacker);
        var attacks = game.Record<CreatureAttacksEvent>();
        var choices = game.Record<TargetsChosenEvent>();
        using (game.Game.EnterScope())
            await EntersAttacking.PutAsync(ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(game.Alice),
                    chosenTargets: null), source,
                () => game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, game.Alice), defender: game.Bob);
        Assert.Same(game.Bob, LiveAttack.DefenderOf(source));
        Assert.Empty(attacks);
        game.Script(game.Alice).QueueTargets([source]);
        await game.ResolveAsync();
        Assert.Single(choices);
        Assert.Equal(new[] { game.Alice.Id }, game.Game.GoaderIdsInTurnOrder(source));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyGoadsForItsOwnController()
    {
        using var game = new TestGame();
        var original = game.Place(game.Alice, Build(game.Alice, PrintedFrame()));
        var choices = game.Record<TargetsChosenEvent>();
        Permanent copy;
        using (game.Game.EnterScope())
            copy = Assert.Single(TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones));
        game.Script(game.Bob).QueueTargets([original]);
        await game.ResolveAsync();

        var announced = Assert.Single(choices);
        Assert.Same(game.Bob, announced.TargetingController);
        Assert.Same(original, Assert.IsType<Target>(Assert.Single(announced.Targets)).TargetObject);
        Assert.Equal(new[] { game.Bob.Id }, game.Game.GoaderIdsInTurnOrder(original));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(copy));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingOrStackedFiringResolvesIndependentlyInANestedFork(bool stacked)
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, new Creature("Target", "", 1, 1));
        var source = game.Enter(game.Alice, Build(game.Alice, PrintedFrame()));
        if (stacked)
        {
            game.Script(game.Alice).QueueTargets([target]);
            await Announce(game, game.Alice);
        }

        var parent = Fork(game.Game);
        var child = Fork(parent.Game.Game);
        foreach (var (sandbox, agent) in new[] { child, parent })
        {
            Assert.True(sandbox.State.IsComplete);
            var clone = Assert.IsAssignableFrom<Permanent>(sandbox.Game.TryGet(target.Ref));
            var firing = Assert.IsType<TriggeredAbility>(stacked ? sandbox.Game.Services.Stack.Top
                : Assert.Single(sandbox.Game.Services.Triggers.WaitingOrDelayed));
            Assert.Equal(source.Ref, firing.SourceObject);
            if (!stacked) agent.QueueTargets([clone]);
            else Assert.Same(clone, Assert.Single(firing.ChosenTargets[0]));
            using (sandbox.UncheckedDriver.Open()) await sandbox.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(new[] { game.Alice.Id }, sandbox.Game.GoaderIdsInTurnOrder(clone));
            Assert.Null(game.Game.GoaderIdsInTurnOrder(target));
        }

        if (!stacked) game.Script(game.Alice).QueueTargets([target]);
        await game.ResolveAsync();
        Assert.Equal(new[] { game.Alice.Id }, game.Game.GoaderIdsInTurnOrder(target));

        (SandboxGame Game, ScriptedAgent Agent) Fork(Majik.Core.Game.Game from)
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            var fork = SandboxGame.From(from.Players, new GameRandom(7), player =>
                    player.Id == game.Alice.Id ? agent : new ScriptedAgent { PlainAnswers = true },
                from.Services.Stack, from.Services.TurnState, EmbeddedCardRepository.Shared);
            return (fork, agent);
        }
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task ReplacingTheEntryWithExileLeavesNoFiring()
    {
        using var game = new TestGame();
        var source = Build(game.Alice, PrintedFrame());
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => ReferenceEquals(move.Card, source) && move.ToZone == ZoneType.Battlefield,
            (move, _) => move with { ToZone = ZoneType.Exile }));
        game.Enter(game.Alice, source);
        Assert.Equal(ZoneType.Exile, source.Zone);
        Assert.Empty(game.Services.Triggers.WaitingOrDelayed);
        await game.ResolveAsync();
    }

    private static async Task Declare(TestGame game, Player controller, Player defender, Permanent attacker)
    {
        using var scope = game.Game.EnterScope();
        var script = game.Script(controller);
        script.QueueAttackers(new CombatPlan([new(attacker, defender)]));
        var request = new AttackRequest(controller, [attacker], game.Players,
            game.Services.Effects, game.Services.AttackRestrictions);
        var context = new DeclarationContext(controller, script, game.Context(controller),
            game.Services.Effects, game.Services.EventBus);
        var proposal = await AttackDeclaring.RunAsync(request, context, default);
        AttackDeclaring.Commit(proposal, game.Game.BeginCombat(controller), context);
    }

    private static async Task Announce(TestGame game, Player active)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(active,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(active));
    }

    private static async Task Verify(TestGame game, Player controller, Player opponent, Permanent source)
    {
        var target = game.Place(opponent, new Creature("Target", "", 1, 1));
        var other = game.Place(opponent, new Creature("Other", "", 1, 1));
        var choices = game.Record<TargetsChosenEvent>();
        game.Script(controller).QueueTargets([target]);
        if (source.Zone == ZoneType.Battlefield) await Declare(game, controller, opponent, source);
        else game.Enter(controller, source);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(target));
        await game.ResolveAsync();
        var announced = Assert.Single(choices);
        Assert.Same(controller, announced.TargetingController);
        Assert.Same(target, Assert.IsType<Target>(Assert.Single(announced.Targets)).TargetObject);
        Assert.Equal(new[] { controller.Id }, game.Game.GoaderIdsInTurnOrder(target));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(source));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(other));
    }

    private sealed class PartitionGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame) =>
            Verify(game, game.Alice, game.Bob, Build(game.Alice, frame));

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            Verify(game, table.You, table.Foe, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("enters or attacks", "enters", StringComparison.Ordinal);
            yield return line.Replace("goad", "you may goad", StringComparison.Ordinal);
            yield return line.Replace("target creature", "another target creature", StringComparison.Ordinal);
            yield return line.Replace("target creature", "target creature an opponent controls", StringComparison.Ordinal);
            yield return line.Replace("target creature", "up to two target creatures", StringComparison.Ordinal);
            yield return line.Replace("creature.", "creature until end of turn.", StringComparison.Ordinal);
            yield return line.Replace("creature.", "creature, then draw a card.", StringComparison.Ordinal);
        }
    }
}
