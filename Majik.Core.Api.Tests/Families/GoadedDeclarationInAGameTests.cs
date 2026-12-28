using System.Diagnostics;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit.Abstractions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GoadedDeclarationInAGameTests(ITestOutputHelper output)
{
    internal const string Head = "Whenever one or more goaded creatures attack";
    internal const string Words = "put a +1/+1 counter on target creature you control";
    private const string Kang = "Kang, Suspicious Captain";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoGoadedAttackersShareOneTriggerEvenAcrossDefenders(int seats)
    {
        using var game = Table(seats);
        var (you, attacker) = (game.Alice, game.Bob);
        var source = Listener(game);
        var target = Creature(game, you);
        var first = Creature(game, attacker);
        var second = Creature(game, attacker);
        var plain = Creature(game, attacker);
        var other = seats == 2 ? you : game.Carol;
        var last = game.Players[^1];
        game.SetTurn(attacker);
        using (game.Game.EnterScope())
        {
            Assert.True(game.Game.Goad(you, first));
            Assert.True(game.Game.Goad(last, second, DurationDef.Indefinite));
        }

        game.Script(you).QueueTargets([target]);
        WatchFiring(game, you, source);
        game.Script(attacker).QueueAttackers(new CombatPlan(
            [new(first, other), new(second, you), new(plain, other)]));

        await game.RunTurnAsync(attacker);

        Assert.Equal(1, Counters(target));
        Assert.Equal(0, Counters(source));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KangAndItsChosenCreatureEachAttackAndRewardItsController(int seats)
    {
        using var game = Table(seats);
        var (you, foe) = (game.Alice, game.Bob);
        var ally = Creature(game, you);
        var paired = Creature(game, foe);
        game.Place(you, "Doubling Season");
        game.SetTurn(you);
        game.Script(you).QueueTargets([paired]);
        var captain = (Permanent)await game.EnterAsync(you, Kang);
        await game.ResolveAsync();

        Assert.Empty(CardPlayability.RefusedIn([Kang], EmbeddedCardRepository.Shared, seats));
        Assert.True(game.Game.IsGoadedBy(you, captain));
        Assert.True(game.Game.IsGoadedBy(you, paired));
        captain.ClearSummoningSickness();
        game.Script(you).QueueTargets([ally]);
        WatchFiring(game, you, captain);
        game.Script(you).QueueAttackers(new CombatPlan([new(captain, foe)]));
        await game.RunTurnAsync(you);
        Assert.Equal(2, Counters(ally));
        Assert.Equal(0, Counters(captain));

        var defender = seats == 2 ? you : game.Carol;
        game.SetTurn(foe, turn: 2);
        paired.ClearSummoningSickness();
        game.Script(you).QueueTargets([ally]);
        WatchFiring(game, you, captain, () =>
        {
            game.Leave(captain, ZoneType.Exile);
            Assert.Null(game.Game.GoaderIdsInTurnOrder(paired));
        });
        game.Script(foe).QueueAttackers(new CombatPlan([new(paired, defender)]));
        await game.RunTurnAsync(foe, turn: 3);
        Assert.Equal(4, Counters(ally));
    }

    [Theory]
    [InlineData("control")]
    [InlineData("blink")]
    [InlineData("prohibited")]
    public async Task ACounterRequiresTheSameLegalRecipientAtResolution(string change)
    {
        using var game = Table(4);
        var (you, foe) = (game.Alice, game.Bob);
        var source = Listener(game);
        var target = Creature(game, you);
        var attacker = Creature(game, foe);
        game.SetTurn(foe);
        using (game.Game.EnterScope()) Assert.True(game.Game.Goad(you, attacker));
        game.Script(you).QueueTargets([target]);
        WatchFiring(game, you, source, () =>
        {
            if (change == "control")
                game.Services.Effects.Register(ControlEffects.Gain(target, foe));
            else if (change == "blink")
            {
                game.Leave(target, ZoneType.Exile);
                game.MoveOntoBattlefield(you, target);
            }
            else game.Place(you, "Solemnity");
        });
        game.Script(foe).QueueAttackers(new CombatPlan([new(attacker, game.Carol)]));
        await game.RunTurnAsync(foe);
        Assert.Equal(0, Counters(target));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoadingAfterDeclarationDoesNotTrigger(bool putAttacking)
    {
        using var game = Table(4);
        var (you, foe) = (game.Alice, game.Bob);
        var source = Listener(game);
        var target = Creature(game, you);
        var attacker = putAttacking ? (Permanent)game.Place(foe, "Hanweir Garrison") : Creature(game, foe);
        attacker.ClearSummoningSickness();
        if (putAttacking)
            game.Place(you, (Card)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Goad", "")
                .WithAbility(RuleEffects.StaticGoad(Selector.Permanents(ObjectFilter.Token & ObjectFilter.Is(CardType.Creature))))
                .Build(), you));
        else
            game.Script(foe).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                Assert.True(game.Game.Goad(you, attacker));
                return PriorityAction.Pass;
            });
        game.SetTurn(foe);
        game.Script(you).OtherTargets = _ => throw new InvalidOperationException("No goaded creature was declared.");
        game.Script(foe).QueueAttackers(new CombatPlan([new(attacker, game.Carol)]));
        await game.RunTurnAsync(foe);
        if (putAttacking)
            Assert.Equal(2, foe.Zones.Battlefield.CardsView.OfType<Permanent>()
                .Count(creature => creature.IsToken && game.Game.IsGoadedBy(you, creature)));
        Assert.Equal(0, Counters(target));
        Assert.Equal(0, Counters(source));
    }

    [Fact]
    public async Task ACopyAndAStolenCaptainUseTheirOwnControllers()
    {
        using var game = Table(4);
        var (you, foe, copier, thief) = (game.Alice, game.Bob, game.Carol, game.Players[^1]);
        var formerTarget = Creature(game, foe);
        var currentTarget = Creature(game, foe);
        var copyRecipient = Creature(game, copier);
        var stolenRecipient = Creature(game, thief);
        game.SetTurn(you);
        game.Script(you).QueueTargets([formerTarget]);
        var original = (Permanent)await game.EnterAsync(you, Kang);
        await game.ResolveAsync();
        game.Script(copier).QueueTargets([currentTarget]);
        using (game.Game.EnterScope())
            Assert.Single(TokenFactory.CreateCopies(original, copier, 1, game.Services.Zones));
        await game.ResolveAsync();

        game.Services.Effects.Register(ControlEffects.Gain(original, thief));
        Assert.Null(game.Game.GoaderIdsInTurnOrder(formerTarget));
        Assert.True(game.Game.IsGoadedBy(copier, currentTarget));
        game.SetTurn(foe);
        game.Script(copier).QueueTargets([copyRecipient]);
        game.Script(thief).QueueTargets([stolenRecipient]);
        game.Script(you).OtherTargets = _ => throw new InvalidOperationException("The former controller has no trigger.");
        game.Script(foe).QueueAttackers(new CombatPlan([new(currentTarget, you)]));
        await game.RunTurnAsync(foe);

        Assert.Equal(1, Counters(copyRecipient));
        Assert.Equal(1, Counters(stolenRecipient));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsTakeTheCounterFromAnOpponentsAttack(bool clientBot)
    {
        using var game = Table(4);
        var (you, foe) = (game.Alice, game.Bob);
        var source = Listener(game);
        var smaller = Creature(game, you);
        var stronger = (Permanent)game.Place(you, "Colossal Dreadmaw");
        var attacker = Creature(game, foe);
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal(TargetPolarity.Beneficial, TargetEffect.OfRequest(game.Context(you), you, request).Polarity);
            return bot.ChooseTargetsAsync(game.Context(you), request).GetAwaiter().GetResult();
        };
        game.SetTurn(foe);
        using (game.Game.EnterScope()) Assert.True(game.Game.Goad(game.Carol, attacker));
        game.Script(foe).QueueAttackers(new CombatPlan([new(attacker, game.Players[^1])]));
        await game.RunTurnAsync(foe);
        Assert.Equal(1, Counters(stronger));
        Assert.Equal(0, Counters(smaller));
        Assert.Equal(0, Counters(source));
    }

    [Fact]
    public async Task AGoaderCanLeaveWhileTheDeclarationTriggerWaits()
    {
        using var game = Table(4);
        var (you, foe, goader, defender) = (game.Alice, game.Bob, game.Carol, game.Players[^1]);
        var source = Listener(game);
        var target = Creature(game, you);
        var attacker = Creature(game, foe);
        var staticGoad = (Permanent)game.Place(goader, (Card)DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Goad", "")
            .WithAbility(RuleEffects.StaticGoad(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.AnOpponentControls)))
            .Build(), goader));
        game.SetTurn(foe);
        Assert.True(game.Game.IsGoadedBy(goader, attacker));
        game.Script(you).QueueTargets([target]);
        Task? departure = null;
        WatchFiring(game, you, source, () => departure = game.Game.ConcedeWhenNextChecked(goader));
        game.Script(foe).QueueAttackers(new CombatPlan([new(attacker, defender)]));
        await game.RunTurnAsync(foe);
        await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);
        Assert.True(goader.HasLost);
        Assert.NotEqual(ZoneType.Battlefield, staticGoad.Zone);
        Assert.Null(game.Game.GoaderIdsInTurnOrder(attacker));
        Assert.Equal(1, Counters(target));
    }

    [Fact]
    public async Task AStackedTriggerResolvesIndependentlyInAFork()
    {
        using var game = Table(4);
        var (you, foe) = (game.Alice, game.Bob);
        Listener(game);
        var target = Creature(game, you);
        var alternative = Creature(game, you);
        var attacker = Creature(game, foe);
        game.SetTurn(foe, StepStateType.DeclareAttackers);
        game.Script(you).QueueTargets([target]);
        using (game.Game.EnterScope())
        {
            Assert.True(game.Game.Goad(you, attacker));
            LiveAttack.Announce(LiveAttack.Declare(foe, game.Carol, attacker));
        }

        var answering = new ScriptedAgent { PlainAnswers = true };
        var waiting = Fork(player => player.Id == you.Id ? answering : new ScriptedAgent { PlainAnswers = true });
        Assert.True(waiting.State.IsComplete);
        var differentTarget = Assert.IsAssignableFrom<Permanent>(waiting.Game.TryGet(alternative.Ref));
        answering.QueueTargets([differentTarget]);
        using (waiting.UncheckedDriver.Open()) await waiting.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(1, Counters(differentTarget));
        Assert.Equal(0, Counters(alternative));

        using (game.Game.EnterScope())
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(foe,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        var fork = Fork(_ => new ScriptedAgent { PlainAnswers = true });
        Assert.True(fork.State.IsComplete);
        var copy = Assert.IsAssignableFrom<Permanent>(fork.Game.TryGet(target.Ref));
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(1, Counters(copy));
        Assert.Equal(0, Counters(target));

        await game.ResolveAsync();
        Assert.Equal(1, Counters(target));
        Assert.Equal(0, Counters(alternative));

        SandboxGame Fork(Func<Player, IPlayerAgent> agents) =>
            SandboxGame.From(game.Players, new GameRandom(7), agents, game.Services.Stack, game.Services.TurnState,
                EmbeddedCardRepository.Shared);
    }

    [Fact]
    public async Task ThePrintedWordingRoundTripsAndPlays()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Kang)!;
        var line = PrintedLines.Of(card).Single(printed => printed.Number == 2);
        var family = new TriggeredLineFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        Assert.Equal(line.RecordText, family.TryRender(reading));
        Assert.IsType<TriggerDef.PlayerAttacks>(TriggeredLineFamily.Frame(reading)?.When);
        Assert.Null(family.Read(card, "Whenever a goaded creature attacks, put a +1/+1 counter on target creature you control."));
        var proof = ProofRunner.For(new TriggeredLineProof());
        await proof.Baseline(reading);
        Assert.True(await proof.KillsLineRemoval(reading));
    }

    [Fact]
    public async Task OneHundredDeclaredAttackersStillGiveOneCounter()
    {
        using var game = Table(4);
        var (you, foe) = (game.Alice, game.Bob);
        var source = Listener(game);
        var target = Creature(game, you);
        var attacks = Enumerable.Range(0, 100)
            .Select(_ => new AttackerDeclaration(Creature(game, foe), game.Carol)).ToArray();
        var plan = new CombatPlan(attacks);
        game.SetTurn(foe);
        using (game.Game.EnterScope())
        {
            var plain = Measure(false);
            Assert.True(game.Game.Goad(you, attacks[^1].Attacker));
            var goaded = Measure(true);
            output.WriteLine($"100 declared attackers, 64 previews per round. Plain: {plain.Bytes:N0} bytes per round, "
                + $"{plain.Cpu:F3} ms CPU per preview. Last attacker goaded: {goaded.Bytes:N0} bytes per round, "
                + $"{goaded.Cpu:F3} ms CPU per preview.");
            Assert.Equal(plain.Bytes, goaded.Bytes);
        }
        game.Script(you).QueueTargets([target]);
        WatchFiring(game, you, source);
        game.Script(foe).QueueAttackers(plan);
        var individuals = game.Record<CreatureAttacksEvent>();
        var declarations = game.Record<AttackersDeclaredEvent>();
        await game.RunTurnAsync(foe);
        Assert.Equal(1, Counters(target));
        Assert.Equal(100, individuals.Count);
        var declaration = Assert.Single(declarations);
        Assert.All(individuals, attack => Assert.True(attack.Timestamp < declaration.Timestamp));

        (long Bytes, double Cpu) Measure(bool hasGoad)
        {
            const int samples = 64;
            const int rounds = 5;
            using var process = Process.GetCurrentProcess();
            for (var i = 0; i < samples; i++) CombatState.PreviewDeclaration(foe, plan);
            var fingerprint = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            var least = long.MaxValue;
            var cpu = process.TotalProcessorTime;
            for (var round = 0; round < rounds; round++)
            {
                var seen = 0;
                var bytes = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < samples; i++)
                    if (((AttackersDeclaredEvent)CombatState.PreviewDeclaration(foe, plan)[^1]).HasGoadedAttacker) seen++;
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - bytes);
                Assert.Equal(hasGoad ? samples : 0, seen);
            }
            var millis = (process.TotalProcessorTime - cpu).TotalMilliseconds / (samples * rounds);
            Assert.Equal(fingerprint, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
            return (least, millis);
        }
    }

    private static Permanent Listener(TestGame game) => (Permanent)game.Place(game.Alice,
        (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Captain", "", 0, 5)
            .WithAbility(TriggerProductGame.Frame(Head, Words)).Build(), game.Alice));

    private static Permanent Creature(TestGame game, Player owner)
    {
        var creature = TriggerEventGame.Creature(game, owner);
        creature.ClearSummoningSickness();
        return creature;
    }

    private static void WatchFiring(TestGame game, Player controller, Permanent source, Action? respond = null) =>
        game.Script(controller).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Same(source, Assert.Single(game.Services.Stack.GetAll().OfType<TriggeredAbility>()).Source);
            respond?.Invoke();
            return PriorityAction.Pass;
        });

    private static int Counters(Permanent creature) => creature.Counters.Count(CounterType.PlusOnePlusOne);

    private static TestGame Table(int seats)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 12)]);
        return new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }
}
