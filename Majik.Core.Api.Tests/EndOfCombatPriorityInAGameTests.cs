using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 511.1 — the active player gets priority in the end of combat step of every combat phase.</summary>
public sealed class EndOfCombatPriorityInAGameTests
{
    private const StepStateType EndOfCombat = StepStateType.EndOfCombat;
    private static readonly string[] Names = ["Alice", "Bob", "Carol", "Dan"];

    private sealed record Window(StepStateType Step, string Seat, int Stack);

    private static LiveTable Table(int seats, Seat alice, Seat? bob = null) => seats == 2
        ? LiveTable.Create(alice, bob ?? new Seat())
        : LiveTable.Create(alice, bob ?? new Seat(), new Seat(), new Seat());

    private static List<Window> Windows(LiveTable table)
    {
        var windows = new List<Window>();
        table.Observe = prompt =>
        {
            if (prompt.LegalActions is null) return;
            var seat = table.Facade.Seats.ToList().FindIndex(s => s.Id == prompt.PlayerId);
            windows.Add(new(table.Facade.CurrentPhase, Names[seat], table.StackCount));
        };
        return windows;
    }

    private static string[] SeatsAt(IEnumerable<Window> windows, StepStateType step) =>
        windows.Where(w => w.Step == step).Select(w => w.Seat).ToArray();

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACombatWithNoAttackersStillHasAnEndOfCombatStepWithPriorityInTurnOrder(int seats)
    {
        var table = Table(seats, new Seat());
        using var facade = table.Facade;
        var windows = Windows(table);
        var steps = new List<StepStateType>();
        facade.EventBus.Subscribe<StepStartedEvent>(e => steps.Add(e.StepType));

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        // CR 508.8 — only the declare blockers and combat damage steps are skipped.
        Assert.DoesNotContain(StepStateType.DeclareBlockers, steps);
        Assert.DoesNotContain(StepStateType.CombatDamage, steps);
        Assert.Equal(Names.Take(seats), SeatsAt(windows, EndOfCombat));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnInstantAndAnActivatedAbilityCanBeUsedWithAnEmptyStack(int seats)
    {
        var table = Table(seats,
            new Seat(Battlefield: ["Savannah Lions", "Grizzly Bears"]),
            new Seat(Hand: ["Condemn"], Battlefield: ["Desert", "Plains"]));
        using var facade = table.Facade;
        var lions = table.In(table.Alice, ZoneType.Battlefield, "Savannah Lions");
        var bears = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var desert = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Desert");
        var condemn = table.In(table.Bob, ZoneType.Hand, "Condemn");
        var ping = desert.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);
        table.AttackAnswer = _ => new([new(lions.InstanceId, table.Bob.Id), new(bears.InstanceId, table.Bob.Id)]);
        var windows = Windows(table);
        var step = 0;

        await table.RunAsync(_ => null, p =>
        {
            if (p.PlayerId != table.Bob.Id || facade.CurrentPhase != EndOfCombat || table.StackCount > 0) return null;
            switch (step++)
            {
                case 0:
                    Assert.Contains(p.LegalActions!.ActivatableAbilities, a => a.AbilityId == ping.Id);
                    table.PreferTargets.Clear();
                    table.PreferTargets.Add(lions.InstanceId);
                    return new ActivateAbilityCommand(desert.InstanceId, ping.Id);
                case 1:
                    Assert.Contains(condemn.InstanceId, p.LegalActions!.CastableCardIds);
                    table.PreferTargets.Clear();
                    table.PreferTargets.Add(bears.InstanceId);
                    return LiveTable.Cast(condemn);
                default:
                    return null;
            }
        });

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Graveyard, lions.Zone);
        Assert.Equal(ZoneType.Library, bears.Zone);
        Assert.Equal(16, table.Bob.LifeTotal);
    }

    // CR 511.2 — "at end of combat" abilities are on the stack before anyone has priority; the token is
    // still attacking then (CR 511.3 removes creatures only as the step ends).
    [Fact]
    public async Task AtEndOfCombatAbilitiesAreOnTheStackAndAttackersStillAttackingAtTheFirstPriority()
    {
        var table = Table(2, new Seat(Battlefield: ["Kari Zev, Skyship Raider"]));
        using var facade = table.Facade;
        var kari = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Kari Zev, Skyship Raider");
        table.Attack.Add(kari.InstanceId);
        var seen = new List<(int Stack, int Attacking)>();
        table.Observe = p =>
        {
            if (p.LegalActions is null || facade.CurrentPhase != EndOfCombat) return;
            seen.Add((table.StackCount, facade.Game.Combat?.AttackingOrBlocking().Count() ?? 0));
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal([(1, 2), (1, 2), (0, 1), (0, 1)], seen);
    }

    // CR 500.4, 511.2 — what lasts until end of combat is there for the step's priority and gone after.
    [Fact]
    public async Task UntilEndOfCombatManaCanBeSpentInTheEndOfCombatStepAndIsGoneAfter()
    {
        var table = Table(2, new Seat(Hand: ["Lightning Bolt"]));
        using var facade = table.Facade;
        // The back face of The Legend of Roku, so it is in no deck by its own name.
        Creature roku;
        using (facade.Game.EnterScope()) roku = AvatarRokuFactory.Create(table.Alice);
        table.PlaceBuilt(table.Alice, roku);
        var bolt = table.In(table.Alice, ZoneType.Hand, "Lightning Bolt");
        table.Attack.Add(roku.InstanceId);
        var cast = false;
        int? afterwards = null;

        await table.RunAsync(p =>
        {
            if (facade.CurrentPhase == StepStateType.PostCombatMain) afterwards ??= table.Alice.ManaPool.Total;
            if (cast || facade.CurrentPhase != EndOfCombat || table.StackCount > 0) return null;
            cast = true;
            return LiveTable.Cast(bolt);
        });

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
        Assert.Equal(0, afterwards);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryCombatPhaseOfATurnHasItsOwnEndOfCombatPriority(int seats)
    {
        // Aurelia untaps and adds a combat phase the first time she attacks each turn.
        var table = Table(seats, new Seat(Battlefield: ["Aurelia, the Warleader"]));
        using var facade = table.Facade;
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, "Aurelia, the Warleader").InstanceId);
        var windows = Windows(table);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal([.. Names.Take(seats), .. Names.Take(seats)], SeatsAt(windows, EndOfCombat));
    }

    // CR 506.4, 510.4, 511.3 — after two damage steps there is one end of combat step; the attacker and its
    // blocker are in combat for all of it and out of combat in the next phase.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AttackersAndBlockersStayInCombatUntilTheStepEndsAfterFirstStrikeDamage(int seats)
    {
        var table = Table(seats, new Seat(Battlefield: ["Boros Swiftblade"]), new Seat(Battlefield: ["Wall of Omens"]));
        using var facade = table.Facade;
        var swiftblade = table.In(table.Alice, ZoneType.Battlefield, "Boros Swiftblade");
        var wall = table.In(table.Bob, ZoneType.Battlefield, "Wall of Omens");
        table.Attack.Add(swiftblade.InstanceId);
        table.Blocks.Add((wall.InstanceId, swiftblade.InstanceId));
        var began = new List<StepStateType>();
        facade.EventBus.Subscribe<StepStartedEvent>(e => began.Add(e.StepType));
        var inCombat = new List<int>();
        int? afterwards = null;
        table.Observe = p =>
        {
            if (p.LegalActions is null) return;
            var count = facade.Game.Combat?.AttackingOrBlocking().Count() ?? 0;
            if (facade.CurrentPhase == EndOfCombat) inCombat.Add(count);
            if (facade.CurrentPhase == StepStateType.PostCombatMain) afterwards ??= count;
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(2, began.Count(s => s == StepStateType.CombatDamage));
        Assert.Equal(1, began.Count(s => s == EndOfCombat));
        Assert.Equal(Enumerable.Repeat(2, seats), inCombat);
        Assert.Equal(0, afterwards);
    }

    // CR 702.49a — an unblocked attacker is still attacking here, so ninjutsu can be activated; the Ninja
    // enters attacking after damage and is out of combat when the step ends.
    [Fact]
    public async Task NinjutsuCanBeActivatedAfterDamage()
    {
        var table = Table(2, new Seat(Hand: ["Ninja of the Deep Hours"], Battlefield: ["Memnite", "Island", "Island"]));
        using var facade = table.Facade;
        var ninja = (Permanent)table.In(table.Alice, ZoneType.Hand, "Ninja of the Deep Hours");
        var memnite = table.In(table.Alice, ZoneType.Battlefield, "Memnite");
        table.Attack.Add(memnite.InstanceId);
        var activated = false;
        var attacking = false;

        await table.RunAsync(p =>
        {
            if (facade.CurrentPhase != EndOfCombat || table.StackCount > 0) return null;
            if (activated)
            {
                attacking = facade.Game.Combat!.IsAttacking(ninja);
                return null;
            }
            activated = true;
            return new ActivateAbilityCommand(ninja.InstanceId,
                p.LegalActions!.ActivatableAbilities.Single(a => a.PermanentInstanceId == ninja.InstanceId).AbilityId);
        });

        Assert.Empty(table.Problems);
        Assert.True(attacking);
        Assert.Equal(ZoneType.Hand, memnite.Zone);
        Assert.Equal(19, table.Bob.LifeTotal);
        Assert.Null(facade.Game.Combat);
    }

    // CR 800.4j — the active player leaves in the step: the others finish its priority and the turn goes on.
    [Fact]
    public async Task TheStepGoesOnWhenTheActivePlayerLeavesInIt()
    {
        var table = Table(4, new Seat(Battlefield: ["Savannah Lions"]));
        using var facade = table.Facade;
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, "Savannah Lions").InstanceId);
        var windows = Windows(table);
        Task? left = null;
        table.CancelPrompt = p =>
        {
            if (p.PlayerId != table.Alice.Id || left is not null || facade.CurrentPhase != EndOfCombat) return false;
            left = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(_ => null, maxTurns: 2);

        Assert.Empty(table.Problems);
        Assert.Equal(["Alice", "Bob", "Carol", "Dan", "Bob", "Carol", "Dan"], SeatsAt(windows, EndOfCombat));
    }

    // CR 800.4a — a player who has left the game gets no priority.
    [Fact]
    public async Task APlayerWhoLeftIsPassedOverInTheEndOfCombatStep()
    {
        var table = Table(4, new Seat());
        using var facade = table.Facade;
        var windows = Windows(table);
        Task? left = null;
        table.CancelPrompt = p =>
        {
            if (p.PlayerId != table.Bob.Id || left is not null
                || facade.CurrentPhase != StepStateType.BeginningOfCombat) return false;
            left = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(["Alice", "Carol", "Dan"], SeatsAt(windows, EndOfCombat));
    }

    // The client's seats auto-pass: the new step is a prompt only when there is something to do in it.
    [Theory]
    [InlineData("nothing", null, false)]
    [InlineData("land", null, false)]
    [InlineData("land", "stop", true)]
    [InlineData("land", "full control", true)]
    [InlineData("instant", null, true)]
    public async Task AnAutoPassingSeatIsAskedOnlyWhenItHasSomethingToDo(string has, string? setting, bool asked)
    {
        var table = LiveTable.Create(new Seat(), has switch
        {
            "nothing" => new Seat(),
            "land" => new Seat(Battlefield: ["Plains"]),
            _ => new Seat(Hand: ["Condemn"], Battlefield: ["Plains"]),
        });
        using var facade = table.Facade;
        var windows = Windows(table);
        var prefs = new AutoPassPrefs(setting == "full control", setting == "stop"
            ? new Dictionary<string, string> { [nameof(StepStateType.EndOfCombat)] = "theirs" }
            : AutoPassPrefs.Default.PhaseStops);

        await table.RunAsync(_ => null, autoPassPrefs: p => ReferenceEquals(p, table.Bob) ? prefs : null);

        Assert.Empty(table.Problems);
        Assert.Equal(asked, SeatsAt(windows, EndOfCombat).Contains("Bob"));
    }

    // CR 103.8a, 614.10a — a skipped draw step never begins: no priority, nothing triggers for it.
    [Theory]
    [InlineData(2, null, false)]
    [InlineData(4, null, true)]
    [InlineData(4, "Necropotence", false)]
    public async Task ASkippedDrawStepGivesNobodyPriority(int seats, string? skipper, bool hasDrawStep)
    {
        var table = Table(seats, new Seat(Battlefield: skipper is null ? [] : [skipper]));
        using var facade = table.Facade;
        var windows = Windows(table);
        var began = new List<StepStateType>();
        facade.EventBus.Subscribe<StepStartedEvent>(e => began.Add(e.StepType));

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(hasDrawStep, began.Contains(StepStateType.Draw));
        Assert.Equal(hasDrawStep ? Names.Take(seats) : [], SeatsAt(windows, StepStateType.Draw));
    }

    // The steps of a turn, and which of them give priority (CR 500-514). A new step must be listed here.
    [Fact]
    public async Task EveryStepThatGivesPriorityDoesSoAndNoOtherStepDoes()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Fencing Ace"]), new Seat(), new Seat());
        using var facade = table.Facade;
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace").InstanceId);
        var windows = Windows(table);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        // CR 502.4 — none in the untap step; CR 514.3 — none in a cleanup step with nothing to do.
        StepStateType[] without = [StepStateType.Untap, StepStateType.Cleanup];
        Assert.Equal(Enum.GetValues<StepStateType>().Except(without).Order(),
            windows.Select(w => w.Step).Distinct().Order());
        // CR 117.3a — the active player first, in every step.
        Assert.All(windows.GroupBy(w => w.Step), step => Assert.Equal("Alice", step.First().Seat));
    }
}
