using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class PriorityCombatDepartureTests
{
    // CR 104.3a, 117.1. Enqueue wins inside the subscriber, before any pickup.
    [Fact]
    public async Task LosingTheOnlyTargetWithdrawsTheCastAndRebuildsPriority()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Doom Blade"], Battlefield: ["Swamp", "Swamp"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
        using var f = t.Facade;
        var spell = t.In(t.Alice, ZoneType.Hand, "Doom Blade");
        Task<Exception?>? stale = null;
        Task? left = null;
        var refreshed = false;
        t.CancelPrompt = p =>
        {
            if (p.PlayerId != t.Alice.Id || p.LegalActions is not { } legal) return false;
            if (left is not null)
            {
                Assert.DoesNotContain(spell.InstanceId, legal.CastableCardIds);
                refreshed = true;
                return false;
            }
            if (!legal.CastableCardIds.Contains(spell.InstanceId)) return false;
            left = f.ConcedeAsync(t.Bob.Id);
            stale = Record.ExceptionAsync(() => f.SubmitAsync(LiveTable.Cast(spell) with { PlayerId = t.Alice.Id }));
            return true;
        };
        await t.RunAsync(_ => null);
        Assert.Empty(t.Problems);
        Assert.IsType<InvalidOperationException>(await stale!.WaitAsync(HangGuard.Bound));
        await left!.WaitAsync(HangGuard.Bound);
        Assert.True(refreshed);
        Assert.DoesNotContain(f.Log.Actions, a => a.Command is CastSpellCommand);
        Assert.Single(f.Game.Departures);
    }

    // CR 117.4, 700.4, 800.4a/j. The third seat owes no pass. The first
    // two passes suffice even when the holder leaves during the last wait.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DepartureAtTheLastPassPrecedesResolution(bool casterLeaves, bool afterPass)
    {
        var t = LiveTable.Create(new Seat(Hand: ["Day of Judgment"],
            Battlefield: ["Plains", "Plains", "Plains", "Plains", "Blood Artist"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat(Battlefield: ["Hill Giant"]));
        using var f = t.Facade;
        var wrath = t.In(t.Alice, ZoneType.Hand, "Day of Judgment");
        t.PreferTargets.Add(t.Bob.Id);
        var events = new List<string>();
        f.EventBus.Subscribe<PlayerLostEvent>(_ => events.Add("left"));
        f.EventBus.Subscribe<PriorityPassedEvent>(e =>
        {
            if (wrath.Zone == ZoneType.Stack) events.Add(e.Player.Name);
        });
        f.EventBus.Subscribe<StackObjectResolvedEvent>(_ => events.Add("resolved"));
        Task? left = null;
        f.EventBus.Subscribe<AllPlayersPassedEvent>(_ =>
        {
            if (afterPass && wrath.Zone == ZoneType.Stack) left ??= f.ConcedeAsync(t.Alice.Id);
        });
        t.CancelPrompt = p =>
        {
            if (afterPass || left is not null || wrath.Zone != ZoneType.Stack || p.PlayerId != t.Carol.Id
                || p.LegalActions is null) return false;
            left = f.ConcedeAsync(casterLeaves ? t.Alice.Id : t.Carol.Id);
            return true;
        };
        await t.RunAsync(t.InMain(() => LiveTable.Cast(wrath)));
        Assert.Empty(t.Problems);
        await left!.WaitAsync(HangGuard.Bound);
        string[] expected = afterPass ? ["Alice", "Bob", "Carol", "left"] : ["Alice", "Bob", "left"];
        Assert.Equal(expected, events.Take(expected.Length));
        Assert.Equal(expected.Length + (casterLeaves ? 0 : 3), events.Count);
        Assert.Equal(casterLeaves ? 20 : 18, t.Bob.LifeTotal);
        Assert.Single(f.Game.Departures);
    }

    // CR 800.4j, 104.1 — these steps survive the attacking player only if the game does.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheActivePlayerConcedesAfterDeclaringAnAttacker(bool threeSeats)
    {
        var alice = new Seat(Hand: ["Giant Growth"], Battlefield: ["Forest", "Grizzly Bears"]);
        var bob = new Seat(Battlefield: ["Hill Giant"]);
        var t = threeSeats ? LiveTable.Create(alice, bob, new Seat()) : LiveTable.Create(alice, bob);
        using var f = t.Facade;
        t.Attack.Add(t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        var steps = new List<StepStateType>();
        var priorityAfterDeparture = new List<Guid>();
        f.EventBus.Subscribe<StepStartedEvent>(e => steps.Add(e.StepType));
        Task? left = null;
        t.CancelPrompt = p =>
        {
            if (f.CurrentPhase != StepStateType.DeclareAttackers || p.LegalActions is null
                || p.PlayerId != t.Alice.Id || f.Game.Combat is null) return false;
            left = f.ConcedeAsync(t.Alice.Id);
            return true;
        };
        f.EventBus.Subscribe<PriorityPassedEvent>(e =>
        {
            if (f.CurrentPhase == StepStateType.DeclareBlockers)
                priorityAfterDeparture.Add(e.Player.Id);
        });

        await t.RunAsync(_ => null);

        Assert.Empty(t.Problems);
        Assert.NotNull(left);
        await left.WaitAsync(HangGuard.Bound);
        Assert.Same(t.Alice, Assert.Single(f.Game.Departures).Player);
        Assert.DoesNotContain(t.Prompts, p => p.BlockOptions is not null);
        var afterAttackers = steps.SkipWhile(s => s != StepStateType.DeclareAttackers).Skip(1).ToArray();
        if (threeSeats)
        {
            Assert.Equal([StepStateType.DeclareBlockers, StepStateType.CombatDamage, StepStateType.EndOfCombat],
                afterAttackers.Take(3));
            Assert.Contains(StepStateType.Cleanup, afterAttackers);
            Assert.Equal(t.Bob.Id, priorityAfterDeparture.First());
            Assert.DoesNotContain(t.Alice.Id, priorityAfterDeparture);
        }
        else
        {
            Assert.Empty(afterAttackers);
            Assert.Same(t.Bob, f.Game.Standing.Winner);
        }
    }

    // CR 508.8, 800.4j — the attacking player leaves while a defender chooses blocks.
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TheActivePlayerConcedesDuringTheBlockChoice_CombatStillFinishes(int seats)
    {
        var alice = new Seat(Battlefield: ["Grizzly Bears"]);
        var bob = new Seat(Battlefield: ["Hill Giant"]);
        var t = seats == 3 ? LiveTable.Create(alice, bob, new Seat())
            : LiveTable.Create(alice, bob, new Seat(), new Seat());
        using var f = t.Facade;
        t.Attack.Add(t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        var steps = new List<StepStateType>();
        var endedAt = new List<StepStateType>();
        var declarations = 0;
        f.EventBus.Subscribe<StepStartedEvent>(e => steps.Add(e.StepType));
        f.EventBus.Subscribe<CombatEndedEvent>(_ => endedAt.Add(steps[^1]));
        f.EventBus.Subscribe<BlockersDeclaredEvent>(_ => declarations++);
        Task? left = null;
        t.CancelPrompt = p =>
        {
            if (p.BlockOptions is null) return false;
            left = f.ConcedeAsync(t.Alice.Id);
            return true;
        };

        await t.RunAsync(_ => null);

        Assert.Empty(t.Problems);
        Assert.NotNull(left);
        await left.WaitAsync(HangGuard.Bound);
        Assert.Single(t.Prompts, p => p.BlockOptions is not null);
        Assert.Equal([StepStateType.DeclareBlockers, StepStateType.CombatDamage, StepStateType.EndOfCombat],
            steps.SkipWhile(s => s != StepStateType.DeclareAttackers).Skip(1).Take(3));
        Assert.Equal([StepStateType.EndOfCombat], endedAt);
        Assert.Equal(1, declarations);
        Assert.Equal(20, t.Bob.LifeTotal);
    }

    [Fact]
    public async Task AGameEndingInTheEmptyBlockersStep_DoesNotStartCombatDamage()
    {
        var t = LiveTable.Create(new Seat(Hand: ["Cloudshift"], Battlefield: ["Plains", "Grizzly Bears"]),
            new Seat());
        using var f = t.Facade;
        var bears = t.In(t.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var cloudshift = t.In(t.Alice, ZoneType.Hand, "Cloudshift");
        t.Attack.Add(bears.InstanceId);
        t.PreferTargets.Add(bears.InstanceId);
        var steps = new List<StepStateType>();
        f.EventBus.Subscribe<StepStartedEvent>(e => steps.Add(e.StepType));
        Task? left = null;
        t.CancelPrompt = p =>
        {
            if (f.CurrentPhase != StepStateType.DeclareBlockers || p.LegalActions is null) return false;
            Assert.Empty(f.Game.Combat!.AttackingCreatures());
            left = f.ConcedeAsync(t.Alice.Id);
            return true;
        };

        await t.RunAsync(p => f.CurrentPhase == StepStateType.DeclareAttackers
            && p.LegalActions?.CastableCardIds.Contains(cloudshift.InstanceId) == true ? LiveTable.Cast(cloudshift) : null);

        Assert.Empty(t.Problems);
        Assert.NotNull(left);
        await left.WaitAsync(HangGuard.Bound);
        Assert.Equal(StepStateType.DeclareBlockers, steps[^1]);
        Assert.Same(t.Bob, f.Game.Standing.Winner);
    }

    // CR 506.4, 509.1, 800.4a. The departing player owns an attacker
    // controlled by the active player. Only the surviving block commits.
    [Fact]
    public async Task StolenAttackerDisappearsBeforeItsBlockIsAccepted()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Hill Giant"]),
            new Seat(Battlefield: ["Raging Goblin"]), new Seat(Battlefield: ["Grizzly Bears"]));
        using var f = t.Facade;
        var stolen = (Permanent)t.In(t.Bob, ZoneType.Battlefield, "Raging Goblin");
        stolen.ChangeController(t.Alice);
        var giant = t.In(t.Alice, ZoneType.Battlefield, "Hill Giant").InstanceId;
        var bear = t.In(t.Carol, ZoneType.Battlefield, "Grizzly Bears").InstanceId;
        t.AttackAnswer = _ => new([new(giant, t.Carol.Id), new(stolen.InstanceId, t.Carol.Id)]);
        t.Blocks.Add((bear, giant));
        Task<Exception?>? stale = null;
        var events = new List<string>();
        f.EventBus.Subscribe<AttackersDeclaredEvent>(_ => events.Add("attack"));
        f.EventBus.Subscribe<PlayerLostEvent>(_ => events.Add("left"));
        f.EventBus.Subscribe<CreatureBlocksEvent>(e => events.Add(e.BlockedAttacker.Name));
        f.EventBus.Subscribe<BlockersDeclaredEvent>(_ => events.Add("blocks"));
        t.CancelPrompt = p =>
        {
            if (p.BlockOptions is null || stale is not null) return false;
            Assert.Contains(stolen.InstanceId, p.AttackerIds!);
            _ = f.ConcedeAsync(t.Bob.Id);
            stale = Record.ExceptionAsync(() => f.SubmitAsync(
                new DeclareBlockersCommand([new(bear, stolen.InstanceId)]) { PlayerId = p.PlayerId }));
            return true;
        };
        await t.RunAsync(_ => null);
        Assert.Empty(t.Problems);
        Assert.IsType<InvalidOperationException>(await stale!.WaitAsync(HangGuard.Bound));
        Assert.Equal(["attack", "left", "Hill Giant", "blocks"], events);
        Assert.Single(f.Log.Actions, a => a.Command is DeclareBlockersCommand);
    }

    // CR 508.1f-j. Releasing a provisional tap must not lose an accepted
    // declaration, replay a payment or announce the creature twice.
    [Fact]
    public async Task ADeclarationSurvivesWithdrawalOfItsCostQuestion()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Hill Giant", "Wastes", "Wastes"]),
            new Seat(Battlefield: ["Propaganda"]), new Seat());
        using var f = t.Facade;
        t.Attack.Add(t.In(t.Alice, ZoneType.Battlefield, "Hill Giant").InstanceId);
        Task? left = null;
        t.CancelPrompt = p =>
        {
            if (left is not null || p.YesNoView is null) return false;
            left = f.ConcedeAsync(t.Carol.Id);
            return true;
        };
        await t.RunAsync(_ => null);
        Assert.Empty(t.Problems);
        await left!.WaitAsync(HangGuard.Bound);
        Assert.Single(f.Log.Actions, a => a.Command is DeclareAttackersCommand);
        Assert.Single(f.Log.Actions, a => a.Command is ChooseYesNoCommand);
        Assert.Equal(17, t.Bob.LifeTotal);
    }

    [Fact]
    public async Task AStillLegalDivisionIsKeptWhenTheNextOneIsWithdrawn()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Colossal Dreadmaw", "Colossal Dreadmaw"]),
            new Seat(Battlefield: ["Grizzly Bears", "Grizzly Bears"]), new Seat());
        using var f = t.Facade;
        foreach (var (source, blocker) in t.Alice.Zones.Battlefield.GetCards().Zip(t.Bob.Zones.Battlefield.GetCards()))
        {
            t.Attack.Add(source.InstanceId);
            t.Blocks.Add((blocker.InstanceId, source.InstanceId));
        }
        var questions = 0;
        Task? left = null;
        t.CancelPrompt = p =>
        {
            if (p.DamageDivisionView is not { Combat: true } || ++questions != 2) return false;
            left = f.ConcedeAsync(t.Carol.Id);
            return true;
        };
        await t.RunAsync(_ => null);
        Assert.Empty(t.Problems);
        await left!.WaitAsync(HangGuard.Bound);
        Assert.Equal(3, questions);
        Assert.Equal(2, f.Log.Actions.Count(a => a.Command is ChooseDamageDivisionCommand));
        Assert.Equal(12, t.Bob.LifeTotal);
    }

    [Fact]
    public async Task ADepartedDefenderReceivesNoTrampleDamage()
    {
        var t = LiveTable.Create(new Seat(Battlefield: ["Colossal Dreadmaw"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
        using var f = t.Facade;
        var attacker = t.In(t.Alice, ZoneType.Battlefield, "Colossal Dreadmaw").InstanceId;
        t.Attack.Add(attacker);
        t.Blocks.Add((t.In(t.Bob, ZoneType.Battlefield, "Grizzly Bears").InstanceId, attacker));
        Task? left = null;
        t.CancelPrompt = p =>
        {
            if (p.DamageDivisionView is not { Combat: true }) return false;
            left = f.ConcedeAsync(t.Bob.Id);
            return true;
        };
        await t.RunAsync(_ => null);
        Assert.Empty(t.Problems);
        await left!.WaitAsync(HangGuard.Bound);
        Assert.Single(f.Game.Departures);
        Assert.Equal(20, t.Bob.LifeTotal);
        Assert.DoesNotContain(f.Log.Actions, a => a.Command is ChooseDamageDivisionCommand);
    }
}
