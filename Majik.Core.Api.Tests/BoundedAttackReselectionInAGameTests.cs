using System.Collections.Immutable;
using System.Text.Json;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class BoundedAttackReselectionInAGameTests
{
    private const string Tuvok = "Tuvok, Chief Tactical Officer";
    private const string Planetar = "Windshaper Planetar";

    [Fact]
    public async Task ThePrintedTriggerMovesTwoAttacksIndependently()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var first = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var printed = EmbeddedCardRepository.Shared.GetByName(Tuvok)!;
        var line = PrintedLines.Of(printed).Single(line => line.Number == 2).RecordText;
        var family = new TriggeredLineFamily();
        var definition = CardDefinition.Creature(printed.Name, "2U", 2, 3);
        if (family.Read(printed, line) is { } reading)
            definition.WithAbility(Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value)));
        var card = game.Place(game.Carol, DefinitionBuild.Build(definition.Build(), game.Carol), ZoneType.Hand);
        var changes = game.Record<AttackTargetChangedEvent>();

        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob)]));
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Script(game.Carol).QueueTargets([first, second]);
            game.Script(game.Carol).QueueChoice(_ => [game.Players[3]]);
            game.Script(game.Carol).QueueChoice(_ => [game.Carol]);
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Carol);
            return PriorityAction.Pass;
        });

        var life = game.Bob.LifeTotal;
        await game.PlayOnAsync(game.Alice, 5, 5);

        changes.Select(e => e.DefendingPlayer).Should().Equal(game.Players[3], game.Carol);
        game.Players[3].LifeTotal.Should().Be(life - 6);
        game.Carol.LifeTotal.Should().Be(life - 2);
        game.Bob.LifeTotal.Should().Be(life);
    }

    [Theory]
    [InlineData("one", "", 1)]
    [InlineData("three", "s", 3)]
    [InlineData("ten", "s", 10)]
    public void ANewNameAndPrintedCapRoundTrip(string count, string plural, int cap)
    {
        var line = $"When Witness enters during the declare attackers step, choose up to {count} target attacking creature{plural}."
            + " For each of them, you may reselect which player or permanent that creature is attacking.";
        var row = new CardEntity { Name = "Witness", TypeLine = "Creature", OracleText = line };
        var family = Assert.Single(DefinitionGenerator.Readers, reader => reader.Read(row, line) is not null);
        var reading = family.Read(row, line)!;
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        var target = Assert.Single(frame.Targets);
        Assert.Equal((0, cap), (target.Min, target.Max));
        Assert.Equal(line, family.TryRender(reading));
        Assert.Equal(frame, Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, row, out _));
    }

    // CR 608.2b, 702.26b: each legal target survives the failure of the other target.
    [Theory]
    [InlineData(0, 0, 0, false)]
    [InlineData(1, 0, 1, false)]
    [InlineData(2, 1, 1, false)]
    [InlineData(2, 2, 0, false)]
    [InlineData(2, 1, 1, true)]
    public async Task OnlyChosenAttackersStillInCombatCanMove(int chosen, int removeCount, int moved, bool blink)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var first = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Permanent[] attackers = [first, second];
        var source = game.Place(game.Carol, Tuvok, ZoneType.Hand);
        var script = game.Script(game.Carol);
        var changes = game.Record<AttackTargetChangedEvent>();
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Carol, "2U");
            script.QueueTargets(attackers.Take(chosen).Cast<object>().ToArray());
            for (var i = 0; i < moved; i++) script.QueueChoice(_ => [game.Players[3]]);
            return new PriorityAction.CastSpell(source, []);
        });
        var removed = false;
        for (var i = 0; i < 5; i++)
        {
            game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                if (!removed && removeCount > 0 && game.Services.Stack.Top is TriggeredAbility { Source: var card }
                    && ReferenceEquals(card, source))
                {
                    removed = true;
                    if (blink)
                    {
                        game.Leave(first, ZoneType.Exile);
                        using var scope = game.Game.EnterScope();
                        game.Services.Zones.MoveCard(first, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
                    }
                    else PhaseGroups.Apply(attackers.Take(removeCount).ToArray(), []);
                    game.Leave(source, ZoneType.Exile);
                }
                return PriorityAction.Pass;
            });
        }

        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.Equal(removeCount > 0, removed);
        var target = Assert.Single(script.TargetRequestsSeen);
        Assert.Equal((0, 2), (target.MinTargets, target.MaxTargets));
        target.LegalCandidates.Should().BeEquivalentTo(attackers);
        changes.Select(e => e.Attacker).Should().Equal(attackers.Take(chosen).Skip(removeCount));
        Assert.Equal(moved, changes.Count);
    }

    [Theory]
    [InlineData(2, 0, 0, false)]
    [InlineData(2, 1, 0, false)]
    [InlineData(2, 100, 0, false)]
    [InlineData(4, 1, 1, false)]
    [InlineData(4, 100, 100, false)]
    [InlineData(4, 100, 100, true)]
    public async Task PlanetarAsksOncePerAttackerWithAnotherDefender(int seats, int count, int expected, bool move)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        game.Bob.LifeTotal = 20 + 2 * count;
        if (move) game.Players[3].LifeTotal = game.Bob.LifeTotal;
        var source = game.Place(game.Bob, Planetar, ZoneType.Hand);
        var script = game.Script(game.Bob);
        var asks = 0;
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attackers.Select(a => new AttackerDeclaration(a, game.Bob)).ToArray()));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Bob, "4W");
            return new PriorityAction.CastSpell(source, []);
        });
        script.OtherDeclarativeChoice = request =>
        {
            if (request.Reselects is not { } reselect) return null;
            Assert.Same(attackers[asks++], reselect.Attacker);
            Assert.Same(game.Bob, reselect.Current);
            return move ? [game.Players[3]] : [];
        };
        var attacks = game.Record<CreatureAttacksEvent>();
        var moves = game.Record<AttackTargetChangedEvent>();

        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.Equal(count, attacks.Count);
        Assert.Equal(expected, asks);
        Assert.Empty(script.TargetRequestsSeen);
        Assert.Equal(move ? count : 0, moves.Count);
        Assert.True(((Permanent)source).IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2, true, Tuvok)]
    [InlineData(2, false, Tuvok)]
    [InlineData(4, true, Tuvok)]
    [InlineData(4, false, Tuvok)]
    [InlineData(2, true, Planetar)]
    [InlineData(2, false, Planetar)]
    [InlineData(4, true, Planetar)]
    [InlineData(4, false, Planetar)]
    public async Task BothBotsUseTheReselectionsThatProtectThem(int seats, bool heuristic, string name)
    {
        using var size = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var bot = seats == 2 ? game.Bob : game.Carol;
        var first = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var second = (Permanent)game.Place(game.Alice, seats == 2 ? "Craw Wurm" : "Grizzly Bears");
        var walker = (Permanent)game.Place(bot, "Jace Beleren");
        var source = game.Place(bot, name, ZoneType.Hand);
        if (seats == 4) game.Place(game.Players[3], "Craw Wurm");
        var changes = game.Record<AttackTargetChangedEvent>();
        game.SetTurn(game.Alice, turn: 5);
        var attacks = new List<AttackerDeclaration> { new(first, walker), new(second, seats == 2 ? walker : bot) };
        if (seats == 2)
        {
            var brontodon = (Permanent)game.Place(game.Alice, "Ancient Brontodon");
            attacks.Add(new(brontodon, bot));
        }
        game.Script(game.Alice).QueueAttackers(new CombatPlan(attacks));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.SetAgent(bot, heuristic ? new HeuristicBotAgent()
                : new Majik.Bot.BotPlayerAgent(bot, new Majik.Bot.BotConfig("Burn", PrioritySearchEnabled: false)));
            game.Enter(bot, source);
            return PriorityAction.Pass;
        });

        await game.PlayOnAsync(game.Alice, 5, 5);

        changes.Select(change => change.Attacker).Should().Equal(seats == 2 ? [first] : [first, second]);
        foreach (var change in changes)
            Assert.Same(seats == 2 ? bot : game.Players[3], change.DefendingPlayerOrPlaneswalker);
    }

    // CR 506.4c, 508.7a-b: losing the original planeswalker leaves an attacker that can still be moved.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAttackerWithNoDefenderCanBeRedirectedThroughAnAttackTax(bool teamed)
    {
        var teams = teamed ? ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 1).Add(2, 0).Add(3, 1) : null;
        using var game = new TestGame(carol: new(), dave: new(), seatTeams: teams);
        var destination = teamed ? game.Players[3] : game.Carol;
        var attacker = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var walker = game.Place(game.Bob, "Jace Beleren");
        game.Place(destination, "Ghostly Prison");
        var allyWalker = teamed ? game.Place(game.Carol, "Jace Beleren") : null;
        var source = game.Place(game.Carol, Tuvok, ZoneType.Hand);
        var changes = game.Record<AttackTargetChangedEvent>();
        var attacks = game.Record<CreatureAttacksEvent>();
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, walker)]));
        var chooser = game.Script(game.Carol);
        chooser.QueueTargets([attacker]);
        chooser.QueueChoice(candidates =>
        {
            Assert.Contains(destination, candidates);
            Assert.DoesNotContain(game.Alice, candidates);
            if (allyWalker is not null)
            {
                Assert.DoesNotContain(game.Carol, candidates);
                Assert.DoesNotContain(allyWalker, candidates);
            }
            return [destination];
        });
        chooser.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Leave(walker, ZoneType.Exile);
            game.AddMana(game.Carol, "2U");
            return new PriorityAction.CastSpell(source, []);
        });
        var life = destination.LifeTotal;

        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.Same(walker, Assert.Single(attacks).DefendingPlayerOrPlaneswalker);
        Assert.Same(destination, Assert.Single(changes).DefendingPlayer);
        Assert.Equal(life - 6, destination.LifeTotal);
    }

    [Theory]
    [InlineData(StepStateType.BeginningOfCombat, Tuvok, "2U")]
    [InlineData(StepStateType.DeclareBlockers, Tuvok, "2U")]
    [InlineData(StepStateType.BeginningOfCombat, Planetar, "4W")]
    [InlineData(StepStateType.DeclareBlockers, Planetar, "4W")]
    public async Task BothCardsCanFlashInWithoutTriggeringInOtherSteps(StepStateType step, string name, string mana)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var source = game.Place(game.Carol, name, ZoneType.Hand);
        var triggers = game.Record<TriggeredAbilityTriggeredEvent>();
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        game.Script(game.Carol).QueuePriorityAt(step, _ =>
        {
            game.AddMana(game.Carol, mana);
            return new PriorityAction.CastSpell(source, []);
        });

        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.True(((Permanent)source).IsPresentOnBattlefield);
        Assert.Empty(triggers);
    }

    // CR 707.10: the copied trigger retains both targets, with the copy's controller answering their questions.
    [Fact]
    public async Task ATriggerCopyUsesTheSameTargetsAfterTheSourceAndOriginalAreGone()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var first = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var source = game.Place(game.Carol, Tuvok, ZoneType.Hand);
        var copier = game.Players[3];
        var changes = game.Record<AttackTargetChangedEvent>();
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob)]));
        game.Script(game.Carol).QueueTargets([first, second]);
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Carol, "2U");
            return new PriorityAction.CastSpell(source, []);
        });
        game.Script(copier).QueueChoice(_ => []);
        game.Script(copier).QueueChoice(_ => [copier]);
        WhenOnTop(game, source, original =>
        {
            var stack = game.Services.Stack;
            Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, original, copier, game.Services.EventBus));
            Assert.True(stack.Remove(original));
            game.Leave(source, ZoneType.Exile);
        });

        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.Equal(ZoneType.Exile, source.Zone);
        var move = Assert.Single(changes);
        Assert.Same(second, move.Attacker);
        Assert.Same(copier, move.DefendingPlayer);
        Assert.Empty(game.Script(copier).TargetRequestsSeen);
    }

    // CR 113.7a, 506.4, 800.4a: the source leaves first. At the second question a player leaves with the Aura that made the
    // first attacker a creature, so it leaves combat and every later attack moves up one place in the combat record.
    [Fact]
    public async Task ACreatureThatLeavesCombatBetweenTheChoicesShiftsNoOtherChoice()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var dave = game.Players[3];
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone");
        ((Permanent)game.Place(dave, "Ensoul Artifact")).AttachTo(stone);
        var first = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var kept = (Permanent)game.Place(game.Alice, "Hill Giant");
        var last = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var source = game.Place(game.Carol, Planetar, ZoneType.Hand);
        var script = game.Script(game.Carol);
        var asked = new List<Permanent>();
        var moves = game.Record<AttackTargetChangedEvent>();
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(stone, game.Bob), new(first, game.Bob), new(kept, game.Bob), new(last, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Carol, "4W");
            return new PriorityAction.CastSpell(source, []);
        });
        WhenOnTop(game, source, _ => game.Leave(source, ZoneType.Exile));
        script.OtherDeclarativeChoice = request =>
        {
            if (request.Reselects is not { } reselect) return null;
            asked.Add(reselect.Attacker);
            Assert.Same(game.Bob, reselect.Current);
            request.Candidates.Should().BeEquivalentTo(dave.HasLost ? [game.Bob, game.Carol] : new object[] { game.Bob, game.Carol, dave });
            if (asked.Count == 2) game.Game.ConcedeWhenNextChecked(dave);
            return reselect.Attacker == kept ? [] : [game.Carol];
        };
        var (bob, carol) = (game.Bob.LifeTotal, game.Carol.LifeTotal);

        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.True(dave.HasLost);
        Assert.Equal(ZoneType.Exile, source.Zone);
        Assert.Equal([stone, first, first, kept, last], asked);
        Assert.Equal([stone, first, last], moves.Select(e => e.Attacker));
        Assert.Equal((bob - 3, carol - 8), (game.Bob.LifeTotal, game.Carol.LifeTotal));
    }

    private static void WhenOnTop(TestGame game, Card source, Action<StackEntry> act)
    {
        var done = false;
        foreach (var seat in game.Players.Concat(game.Players))
        {
            game.Script(seat).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                if (!done && game.Services.Stack.Top is TriggeredAbility trigger && ReferenceEquals(trigger.Source, source))
                {
                    done = true;
                    var entry = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>(),
                        entry => ReferenceEquals(entry.Object, trigger));
                    act(entry);
                }
                return PriorityAction.Pass;
            });
        }
    }

    [Fact]
    public async Task AStackForkCanRedirectTheFirstTargetDifferently()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var first = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var source = game.Place(game.Carol, Tuvok, ZoneType.Hand);
        var dave = game.Players[3];
        var changes = game.Record<AttackTargetChangedEvent>();
        SandboxGame? fork = null;
        game.SetTurn(game.Alice, turn: 5);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Bob)]));
        game.Script(game.Carol).QueueTargets([first, second]);
        game.Script(game.Carol).QueueChoice(_ => [dave]);
        game.Script(game.Carol).QueueChoice(_ => []);
        game.Script(game.Carol).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(game.Carol, "2U");
            return new PriorityAction.CastSpell(source, []);
        });
        WhenOnTop(game, source, _ =>
        {
            fork = SandboxGame.From(game.Players, new GameRandom(508), seat =>
            {
                var agent = new ScriptedAgent { PlainAnswers = true };
                if (seat.Id == game.Carol.Id)
                {
                    agent.QueueChoice(options => [options.OfType<Player>().Single(p => p.Id == game.Carol.Id)]);
                    agent.QueueChoice(_ => []);
                }
                return agent;
            }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        });

        await game.PlayOnAsync(game.Alice, 5, 5);

        Assert.Same(dave, Assert.Single(changes).DefendingPlayer);
        Assert.NotNull(fork);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        var combat = fork.Game.Combat!;
        Assert.Equal(game.Carol.Id, combat.DefendingPlayerOf((Permanent)fork.State.CardMap[first.InstanceId])?.Id);
        Assert.Equal(game.Bob.Id, combat.DefendingPlayerOf((Permanent)fork.State.CardMap[second.InstanceId])?.Id);
        Assert.Equal([game.Bob.Id], combat.OpponentsAttackedBy(fork.State.PlayerFor(game.Alice)));
    }

    [Theory]
    [InlineData(Tuvok, 2, false)]
    [InlineData(Tuvok, 4, false)]
    [InlineData(Planetar, 4, true)]
    public async Task AClientReplaysBothChoicesIncludingADeparture(string name, int seats, bool concede)
    {
        LiveTable Position()
        {
            Seat attacking = new(Battlefield: ["Craw Wurm", "Grizzly Bears"]);
            Seat choosing = new(Hand: [name], Battlefield: name == Tuvok
                ? ["Island", "Island", "Island", "Jace Beleren"]
                : ["Plains", "Plains", "Plains", "Plains", "Plains"]);
            var table = seats == 2 ? LiveTable.Create(attacking, choosing)
                : LiveTable.Create(attacking, new Seat(), choosing, new Seat());
            foreach (var attacker in table.Alice.Zones.Battlefield.CardsView.OfType<Permanent>())
                attacker.ClearSummoningSickness();
            table.KeepOpeningHands = true;
            return table;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(513));
        var live = Position();
        using var facade = live.Facade;
        var chooser = seats == 2 ? live.Bob : live.Carol;
        var source = live.In(chooser, ZoneType.Hand, name);
        var defender = seats == 2 ? live.In(chooser, ZoneType.Battlefield, "Jace Beleren").InstanceId : facade.Seats[3].Id;
        live.Attack.Add(live.In(live.Alice, ZoneType.Battlefield, "Craw Wurm").InstanceId);
        live.Attack.Add(live.In(live.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        live.TargetAnswer = p => p.PlayerId == chooser.Id ? new ChooseTargetsCommand(live.Attack) : null;

        static bool IsReselection(PromptDto p) => p.Label is { } label && label.StartsWith("Choose what ", StringComparison.Ordinal)
            && label.EndsWith(" is attacking", StringComparison.Ordinal);
        var answers = 0;
        live.ChoiceAnswer = p => IsReselection(p) ? new ChoiceCommand("PickOne", answers++ == 0 ? [defender] : []) : null;
        Task? departure = null;
        live.CancelPrompt = p =>
        {
            if (!concede || answers != 1 || departure is not null || !IsReselection(p)) return false;
            departure = facade.ConcedeAsync(chooser.Id);
            return true;
        };
        var changes = new List<(Guid Attacker, Guid? Defender)>();
        facade.Game.Services.EventBus.Subscribe<AttackTargetChangedEvent>(
            e => changes.Add((e.Attacker.InstanceId, e.DefendingPlayer?.Id)));

        await live.RunAsync(_ => null, p => p.PlayerId == chooser.Id && source.Zone == ZoneType.Hand
            && facade.CurrentPhase == StepStateType.DeclareAttackers ? LiveTable.Cast(source) : null).WaitAsync(HangGuard.Bound);
        if (departure is not null) await departure.WaitAsync(HangGuard.Bound);
        Assert.Empty(live.Problems);
        Assert.Equal(concede, chooser.HasLost);
        Assert.Equal(concede ? 1 : 2, answers);
        Assert.Equal((live.Attack[0], (Guid?)(seats == 2 ? chooser.Id : defender)), Assert.Single(changes));

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;
        var replayChanges = new List<(Guid Attacker, Guid? Defender)>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(513));
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade, current =>
            current.Game.Services.EventBus.Subscribe<AttackTargetChangedEvent>(
                e => replayChanges.Add((e.Attacker.InstanceId, e.DefendingPlayer?.Id)))).WaitAsync(HangGuard.Bound);
        Assert.Equal(changes, replayChanges);
        Assert.Equal(Fingerprint(facade), Fingerprint(replay));

        static string Fingerprint(GameFacade table) =>
            StateFingerprint.Of(table.Seats, table.LiveStack, table.Triggers.PendingCount, includeStackIdentity: true);
    }
}
