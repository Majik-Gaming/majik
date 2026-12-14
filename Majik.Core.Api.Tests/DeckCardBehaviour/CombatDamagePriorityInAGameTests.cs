using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.BotReplay;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class CombatDamagePriorityInAGameTests
{
    private const StepStateType Damage = StepStateType.CombatDamage;

    [Fact]
    public async Task AnInstantCanResolveBetweenTwoAnnouncedDamageSteps()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Giant Growth"], Battlefield: ["Fencing Ace", "Forest"]), new Seat());
        using var facade = table.Facade;
        var ace = table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace");
        var growth = table.In(table.Alice, ZoneType.Hand, "Giant Growth");
        table.Attack.Add(ace.InstanceId);
        table.PreferTargets.Add(ace.InstanceId);
        var trace = new List<string>();
        var hits = new List<CombatDamageDealtEvent>();
        using var wire = facade.Subscribe(e =>
        {
            if (e.Type == nameof(StepStartedEvent) && e.Payload.GetProperty("step").GetString() is { } step
                && (step == nameof(StepStateType.CombatDamage) || step == nameof(StepStateType.EndOfCombat)))
                trace.Add(step);
        });
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hit =>
        {
            hits.Add(hit);
            trace.Add($"hit {hit.Amount}");
        });
        table.Observe = prompt =>
        {
            if (facade.CurrentPhase != Damage || prompt.LegalActions is not { } legal) return;
            Assert.Equal(20 - hits.Sum(hit => hit.Amount), table.Bob.LifeTotal);
            Assert.All(facade.Seats, seat => Assert.Equal(Damage.ToString(), facade.GetStateFor(seat.Id)!.Phase));
            if (trace[^1] == "hit 1")
                Assert.Contains(growth.InstanceId, legal.CastableCardIds);
            trace.Add($"{facade.Seats.Single(p => p.Id == prompt.PlayerId).Name} {table.StackCount}");
        };

        await table.RunAsync(table.InStep(Damage, () => LiveTable.Cast(growth)));

        Assert.Empty(table.Problems);
        Assert.Equal(["CombatDamage", "hit 1", "Alice 0", "Alice 1", "Bob 1", "Alice 0", "Bob 0",
            "CombatDamage", "hit 4", "Alice 0", "Bob 0", "EndOfCombat"], trace);
        Assert.Equal([true, false], hits.Select(hit => hit.IsFirstStrike));
        Assert.Equal(15, table.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFirstTriggerResolvesBeforeTheSecondHitEvenIfItsSourceLeaves(bool kill)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Fencing Ace"]),
            kill ? new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]) : new Seat());
        using var facade = table.Facade;
        var ace = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace");
        table.Attack.Add(ace.InstanceId);
        table.PreferTargets.Add(ace.InstanceId);
        var trigger = RegisterHitTrigger(facade, ace, draw: kill);
        var hits = new List<int>();
        var draws = new List<CardDrawnEvent>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hit => hits.Add(hit.Amount));
        facade.EventBus.Subscribe<CardDrawnEvent>(draw =>
        {
            if (facade.CurrentPhase == Damage && draw.Player == table.Alice) draws.Add(draw);
        });
        var windows = new List<int>();
        facade.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == Damage) windows.Add(trigger.Resolutions);
        });
        var sawTrigger = false;
        table.Observe = prompt =>
        {
            if (facade.CurrentPhase == Damage && prompt.PlayerId == table.Bob.Id && prompt.LegalActions is not null
                && table.StackCount == 1 && !sawTrigger)
            {
                Assert.Equal([1], hits);
                Assert.Equal(0, trigger.Resolutions);
                sawTrigger = true;
            }
        };
        var bolt = kill ? table.In(table.Bob, ZoneType.Hand, "Lightning Bolt") : null;
        await table.RunAsync(_ => null, p => sawTrigger && bolt is { Zone: ZoneType.Hand }
            && p.LegalActions!.CastableCardIds.Contains(bolt.InstanceId) ? LiveTable.Cast(bolt) : null);

        Assert.Empty(table.Problems);
        Assert.True(sawTrigger);
        Assert.Equal([0, 1], windows);
        Assert.Equal(kill ? new[] { 1 } : new[] { 1, 2 }, hits);
        Assert.Equal(kill ? 1 : 2, trigger.Resolutions);
        Assert.Equal(kill ? ZoneType.Graveyard : ZoneType.Battlefield, ace.Zone);
        Assert.Equal(kill ? 1 : 0, draws.Count);
    }

    [Theory]
    [InlineData("blink", false, 19)]
    [InlineData("blocker", false, 20)]
    [InlineData("blocker", true, 19)]
    public async Task SecondAssignmentUsesCurrentObjectsAndRemembersBlocks(string move, bool trample, int life)
    {
        var spellName = move == "blink" ? "Cloudshift" : "Lightning Bolt";
        var table = LiveTable.Create(new Seat(Hand: [spellName],
            Battlefield: ["Fencing Ace", move == "blink" ? "Plains" : "Mountain"]),
            move == "blink" ? new Seat() : new Seat(Battlefield: ["Grizzly Bears"]));
        using var facade = table.Facade;
        var ace = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace");
        var target = move == "blink" ? ace : (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var original = target.Ref;
        if (trample) ace.AddAbility(new KeywordAbility("Trample", ace, table.Alice));
        if (move == "blocker") table.Blocks.Add((target.InstanceId, ace.InstanceId));
        table.Attack.Add(ace.InstanceId);
        table.PreferTargets.Add(target.InstanceId);
        var hits = new List<CombatDamageDealtEvent>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);

        var spell = table.In(table.Alice, ZoneType.Hand, spellName);
        await table.RunAsync(table.InStep(Damage, () =>
        {
            Assert.Single(hits);
            Assert.True(hits[0].IsFirstStrike);
            return LiveTable.Cast(spell);
        }));

        Assert.Empty(table.Problems);
        Assert.NotEqual(original, target.Ref);
        Assert.Equal(life, table.Bob.LifeTotal);
        Assert.Equal(trample ? 2 : 1, hits.Count);
    }

    [Fact]
    public async Task NinjutsuReturnsTheEarlyHitterAndItsTokenCopyStillHitsAgain()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Ninja of the Deep Hours"],
            Battlefield: ["Fencing Ace", "Island", "Island"]), new Seat());
        using var facade = table.Facade;
        var ace = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace");
        Permanent copy;
        using (facade.Game.EnterScope())
            copy = TokenFactory.CreateCopies(ace, table.Alice).Single();
        var ninja = table.In(table.Alice, ZoneType.Hand, "Ninja of the Deep Hours");
        table.Attack.AddRange([ace.InstanceId, copy.InstanceId]);
        table.PreferTargets.Add(ace.InstanceId);
        table.YesNoAnswer = false;
        var hits = new List<CombatDamageDealtEvent>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);
        var activate = table.InStep(Damage, () =>
        {
            Assert.Equal(18, table.Bob.LifeTotal);
            return new ActivateAbilityCommand(ninja.InstanceId, Ninjutsu.Of(ninja)!.Id);
        });

        await table.RunAsync(activate);

        Assert.Empty(table.Problems);
        Assert.Equal(ZoneType.Hand, ace.Zone);
        Assert.Equal(ZoneType.Battlefield, ninja.Zone);
        Assert.Equal([ace.InstanceId, copy.InstanceId], hits.Where(h => h.IsFirstStrike).Select(h => h.Source.InstanceId));
        Assert.Equal([copy.InstanceId, ninja.InstanceId], hits.Where(h => !h.IsFirstStrike).Select(h => h.Source.InstanceId));
        Assert.Equal(15, table.Bob.LifeTotal);
    }

    [Fact]
    public async Task SecondDivisionAsksForCurrentPowerAndRemainingBlockers()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Lightning Bolt", "Giant Growth"],
            Battlefield: ["Fencing Ace", "Mountain", "Forest"]),
            new Seat(Battlefield: ["Ornithopter", "Wall of Omens", "Wall of Roots"]));
        using var facade = table.Facade;
        var ace = table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace");
        var removed = table.In(table.Bob, ZoneType.Battlefield, "Ornithopter");
        table.Attack.Add(ace.InstanceId);
        table.Blocks.AddRange(table.Bob.Zones.Battlefield.GetCards().Select(c => (c.InstanceId, ace.InstanceId)));
        table.TargetOrder.Enqueue(removed.InstanceId);
        table.TargetOrder.Enqueue(ace.InstanceId);
        var starts = 0;
        facade.EventBus.Subscribe<StepStartedEvent>(e => { if (e.StepType == Damage) starts++; });
        var divisions = new List<(int Step, int Power, string[] Recipients)>();
        table.Observe = p =>
        {
            if (p.DamageDivisionView is not { Combat: true } division) return;
            Assert.Equal(Damage, facade.CurrentPhase);
            divisions.Add((starts, division.TotalDamage, division.Targets.Select(t => t.Name).ToArray()));
        };

        await table.RunAsync(table.InStep(Damage,
            () => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Lightning Bolt")),
            () => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Giant Growth"))));

        Assert.Empty(table.Problems);
        Assert.Collection(divisions, first =>
        {
            Assert.Equal((1, 1), (first.Step, first.Power));
            Assert.Equal(["Ornithopter", "Wall of Omens", "Wall of Roots"], first.Recipients);
        }, second =>
        {
            Assert.Equal((2, 4), (second.Step, second.Power));
            Assert.Equal(["Wall of Omens", "Wall of Roots"], second.Recipients);
        });
    }

    [Theory]
    [InlineData(0, 2, 19)]
    [InlineData(1, 1, 18)]
    public async Task FirstDamageWaitsForTheDefenderToOrderPrevention(int choice, int prevented, int life)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Fencing Ace"]), new Seat());
        using var facade = table.Facade;
        var striker = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace");
        CountersService.Add(striker, CounterType.PlusOnePlusOne, 1);
        table.Attack.Add(striker.InstanceId);
        var amounts = new List<int>();
        var partial = new PreventNextNDamageToAnyTargetShield(1);
        facade.Replacements.Register(partial);
        facade.Replacements.Register(new PreventNextDamageFromChosenSourceShield(table.Bob, (n, _) => amounts.Add(n)));
        table.ModeAnswer = choice;
        var timeline = new List<string>();
        facade.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == Damage) timeline.Add("start");
        });
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hit => timeline.Add($"hit {hit.Amount}"));
        table.Observe = prompt =>
        {
            if (facade.CurrentPhase != Damage) return;
            if (prompt.ModeOptions?.Count == 2)
            {
                Assert.Equal(["start"], timeline);
                Assert.Equal(table.Bob.Id, prompt.PlayerId);
                Assert.Equal(20, table.Bob.LifeTotal);
                Assert.Equal(1, partial.RemainingPool);
                Assert.Empty(amounts);
                timeline.Add("order");
            }
            else if (prompt.LegalActions is not null) timeline.Add("priority");
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(["start", "order", "priority", "priority", "start", $"hit {20 - life}", "priority", "priority"], timeline);
        Assert.Equal([prevented], amounts);
        Assert.Equal(life, table.Bob.LifeTotal);
    }

    [Fact]
    public async Task BeforeCombatDamageCastRestrictionClosesForBothWindows()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Giant Growth"], Battlefield: ["Fencing Ace", "Forest"]), new Seat());
        using var facade = table.Facade;
        var spell = (Card)table.In(table.Alice, ZoneType.Hand, "Giant Growth");
        spell.SetCastTimingRestriction(BerserkFactory.MayCastBeforeCombatDamage);
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace").InstanceId);
        var offers = new List<(StepStateType Step, bool Offered)>();
        table.Observe = p =>
        {
            if (p.PlayerId == table.Alice.Id && p.LegalActions is { } legal
                && facade.CurrentPhase is StepStateType.DeclareBlockers or Damage)
                offers.Add((facade.CurrentPhase, legal.CastableCardIds.Contains(spell.InstanceId)));
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal([(StepStateType.DeclareBlockers, true), (Damage, false), (Damage, false)], offers);
    }

    [Fact]
    public async Task BotReplayConsumesBothDamagePassesInOrder()
    {
        var records = new List<BotDecisionRecord>();
        var live = await Play(script => new RecordingPlayerAgent(script, record =>
        {
            records.Add(record);
            return Task.CompletedTask;
        }));
        var reader = new ScriptedPlayerAgent(records);
        var replayed = await Play(_ => reader);
        Assert.Equal([19, 18], live.LifeAtPriority);
        Assert.Equal(live.LifeAtPriority, replayed.LifeAtPriority);
        Assert.Equal(live.Fingerprint, replayed.Fingerprint);
        Assert.True(reader.Exhausted);

        static async Task<(int[] LifeAtPriority, string Fingerprint)> Play(Func<ScriptedAgent, IPlayerAgent> bot)
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(4535));
            using var game = new TestGame(alice: new(Deck: ["Plains"]));
            var ace = (Permanent)game.Place(game.Alice, "Fencing Ace");
            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(ace, game.Bob)]));
            game.SetAgent(game.Bob, bot(game.Script(game.Bob)));
            var life = new List<int>();
            game.Script(game.Alice).QueuePriorityAt(Damage, _ =>
            {
                life.Add(game.Bob.LifeTotal);
                return PriorityAction.Pass;
            });
            game.Script(game.Alice).QueuePriorityAt(Damage, _ =>
            {
                life.Add(game.Bob.LifeTotal);
                return PriorityAction.Pass;
            });
            await game.RunTurnAsync(game.Alice);
            return (life.ToArray(), StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        }
    }

    [Theory]
    [InlineData("none")]
    [InlineData("Bob")]
    [InlineData("Alice")]
    public async Task ThreeSeatsGetPriorityInOrderAndDeparturesRebuildTheRound(string departing)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Fencing Ace", "Grizzly Bears"]), new Seat(), new Seat());
        using var facade = table.Facade;
        table.AttackAnswer = _ => new([
            new(table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace").InstanceId, table.Bob.Id),
            new(table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears").InstanceId, table.Carol.Id)]);
        var trace = new List<string>();
        Task? left = null;
        Task<Exception?>? stale = null;
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(hit => trace.Add($"hit {hit.TargetPlayer!.Name}"));
        table.CancelPrompt = p =>
        {
            if (facade.CurrentPhase != Damage || p.LegalActions is null) return false;
            var seat = facade.Seats.Single(s => s.Id == p.PlayerId);
            trace.Add(seat.Name);
            if (left is not null || seat.Name != departing) return false;
            left = facade.ConcedeAsync(seat.Id);
            stale = Record.ExceptionAsync(() => facade.SubmitAsync(new PassPriorityCommand { PlayerId = seat.Id }));
            return true;
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        if (left is not null)
        {
            await left.WaitAsync(HangGuard.Bound);
            Assert.IsType<InvalidOperationException>(await stale!.WaitAsync(HangGuard.Bound));
        }
        string[] expected = departing switch
        {
            "Bob" => ["hit Bob", "Alice", "Bob", "Carol", "hit Carol", "Alice", "Carol"],
            "Alice" => ["hit Bob", "Alice", "Bob", "Carol", "Bob", "Carol"],
            _ => ["hit Bob", "Alice", "Bob", "Carol", "hit Bob", "hit Carol", "Alice", "Bob", "Carol"],
        };
        Assert.Equal(expected, trace);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AGameEndingInFirstDamageHasNoSecondStep(bool lethal)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Fencing Ace"]), new Seat());
        using var facade = table.Facade;
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace").InstanceId);
        var starts = new List<StepStateType>();
        facade.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            starts.Add(step.StepType);
            if (lethal && step.StepType == StepStateType.BeginningOfCombat) table.Bob.LoseLife(19);
        });
        var decisions = new List<Guid>();
        Task? left = null;
        table.CancelPrompt = p =>
        {
            if (facade.CurrentPhase != Damage || p.LegalActions is null) return false;
            decisions.Add(p.PlayerId);
            if (lethal || p.PlayerId != table.Bob.Id) return false;
            left = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };

        await table.RunAsync(_ => null);

        if (left is not null) await left.WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        Assert.Single(starts, step => step == Damage);
        Assert.DoesNotContain(StepStateType.EndOfCombat, starts);
        Assert.Equal(lethal ? [] : new[] { table.Alice.Id, table.Bob.Id }, decisions);
        Assert.True(table.Bob.HasLost);
    }

    internal static HitTrigger RegisterHitTrigger(GameFacade facade, Permanent source, bool draw = false)
    {
        var counter = new HitTrigger();
        var trigger = new TriggeredAbility(source, source.Controller!,
            new EventTriggerCondition<CombatDamageDealtEvent>((hit, _) => hit.Source == source),
            effects: [new Effect(draw ? "Draw on combat damage" : "Grow on combat damage", async ctx =>
            {
                counter.Resolutions++;
                if (draw) await Fx.DrawCardsAsync(ctx.Controller, 1, ctx);
                else CountersService.Add(source, CounterType.PlusOnePlusOne, 1);
            })]);
        source.AddAbility(trigger);
        facade.Triggers.RegisterTriggeredAbility(trigger);
        return counter;
    }

    internal sealed class HitTrigger
    {
        public int Resolutions { get; set; }
    }
}
