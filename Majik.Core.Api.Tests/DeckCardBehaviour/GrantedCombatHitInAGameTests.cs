using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class GrantedCombatHitInAGameTests
{
    private const string Adjutant = "Co-Option Adjutant";
    private const string Node = "Supplementation Node";

    [Fact]
    [Validates(Node, 1)]
    public async Task NodeAndMemniteEachGrowOnTheirOwnHit()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Node, "Memnite", "Grizzly Bears"]), new Seat());
        using var facade = table.Facade;
        var node = Find(table, table.Alice, Node);
        var memnite = Find(table, table.Alice, "Memnite");
        var bears = Find(table, table.Alice, "Grizzly Bears");
        var events = new CombatEvents(facade);
        table.Attack.AddRange([node.InstanceId, memnite.InstanceId, bears.InstanceId]);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(15, table.Bob.LifeTotal);
        Assert.Equal(3, events.Hits.Count);
        Assert.Equal(2, events.Firings.Count);
        Assert.Contains((node, table.Alice), events.Firings);
        Assert.Contains((memnite, table.Alice), events.Firings);
        Assert.Equal(1, node.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, memnite.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, bears.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Empty(events.Draws);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NodeCounterTracksTheOriginalBearerThroughControlOrZoneChanges(bool blink)
    {
        var table = StolenMemnite(out var memnite, out var theft, Node);
        using var facade = table.Facade;
        var original = memnite.Ref;
        var events = new CombatEvents(facade);
        var responded = false;

        await table.RunAsync(_ =>
        {
            if (responded || events.Firings.Count == 0 || table.StackCount == 0) return null;
            responded = true;
            if (blink)
            {
                // Rule 400.7. The queued trigger still refers to the object that hit Carol.
                facade.Zones.MoveCardTo(memnite, ZoneType.Exile);
                facade.Zones.MoveCardTo(memnite, ZoneType.Battlefield);
            }
            else facade.Game.Services.Effects.Unregister(theft);
            return null;
        }, maxTurns: blink ? 1 : 4);

        Assert.Empty(table.Problems);
        Assert.True(responded);
        Assert.Equal([(memnite, table.Alice)], events.Firings);
        Assert.All(events.Hits, hit => Assert.Same(table.Carol, hit.TargetPlayer));
        Assert.Equal(blink ? 1 : 2, events.Hits.Count);
        Assert.Equal(blink ? 0 : 1, memnite.Counters.Count(CounterType.PlusOnePlusOne));
        if (blink)
        {
            Assert.NotEqual(original, memnite.Ref);
            Assert.Empty(events.Placements);
        }
        else
        {
            Assert.Equal(original, memnite.Ref);
            Assert.Same(table.Bob, memnite.Controller);
            var placement = Assert.Single(events.Placements);
            Assert.Same(memnite, placement.Target);
            Assert.Equal(CounterType.PlusOnePlusOne, placement.CounterType);
            Assert.Equal(1, placement.Amount);
        }
    }

    [Fact]
    [Validates(Adjutant, 1)]
    public async Task MemniteHitsAndItsControllerDraws()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Adjutant, "Memnite"]), new Seat());
        using var facade = table.Facade;
        var memnite = Find(table, table.Alice, "Memnite");
        var events = new CombatEvents(facade);
        table.Attack.Add(memnite.InstanceId);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Same(memnite, Assert.Single(events.Hits).Source);
        Assert.Equal(19, table.Bob.LifeTotal);
        Assert.Equal([(memnite, table.Alice)], events.Firings);
        Assert.Equal([table.Alice], events.Draws);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task EachBearerTriggersOncePerGrantRegardlessOfDamage(int grants)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Memnite", .. Enumerable.Repeat(Adjutant, grants)]), new Seat());
        using var facade = table.Facade;
        var adjutant = Find(table, table.Alice, Adjutant);
        var memnite = Find(table, table.Alice, "Memnite");
        var events = new CombatEvents(facade);
        table.Attack.AddRange([adjutant.InstanceId, memnite.InstanceId]);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal(16, table.Bob.LifeTotal);
        Assert.Equal(2, events.Hits.Count);
        Assert.Equal(grants, events.Firings.Count(f => f == (adjutant, table.Alice)));
        Assert.Equal(grants, events.Firings.Count(f => f == (memnite, table.Alice)));
        Assert.Equal(Enumerable.Repeat(table.Alice, 2 * grants), events.Draws);
    }

    [Fact]
    public async Task CreatureDamageAndHitsFromNonartifactCreaturesDoNotDraw()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Adjutant, "Memnite", "Grizzly Bears"]),
            new Seat(Battlefield: ["Grizzly Bears"]));
        using var facade = table.Facade;
        var memnite = Find(table, table.Alice, "Memnite");
        var bears = Find(table, table.Alice, "Grizzly Bears");
        var blocker = Find(table, table.Bob, "Grizzly Bears");
        var events = new CombatEvents(facade);
        table.Attack.AddRange([memnite.InstanceId, bears.InstanceId]);
        table.Blocks.Add((blocker.InstanceId, memnite.InstanceId));

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Contains(events.Hits, e => e.Source == memnite && e.Target == blocker);
        Assert.Contains(events.Hits, e => e.Source == bears && e.TargetPlayer == table.Bob);
        Assert.Empty(events.Firings);
        Assert.Empty(events.Draws);
    }

    [Fact]
    public async Task DoubleStrikeTriggersInBothDamageSteps()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Adjutant, "Memnite", "Mountain", "Plains"],
            Hand: ["Boros Charm"]), new Seat());
        using var facade = table.Facade;
        var memnite = Find(table, table.Alice, "Memnite");
        var events = new CombatEvents(facade);
        table.Attack.Add(memnite.InstanceId);
        table.ModeAnswer = 2;
        table.PreferTargets.Add(memnite.InstanceId);

        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Boros Charm"))));

        Assert.Empty(table.Problems);
        Assert.Equal([memnite, memnite], events.Hits.Select(e => e.Source));
        Assert.Equal([(memnite, table.Alice), (memnite, table.Alice)], events.Firings);
        Assert.Equal([table.Alice, table.Alice], events.Draws);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoncombatAndPreventedDamageDoNotTrigger(bool preventCombat)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Adjutant, "Memnite"]), new Seat());
        using var facade = table.Facade;
        var memnite = Find(table, table.Alice, "Memnite");
        var events = new CombatEvents(facade);
        if (preventCombat) table.Attack.Add(memnite.InstanceId);
        var noncombat = new List<DamageDealtEvent>();
        facade.EventBus.Subscribe<DamageDealtEvent>(noncombat.Add);

        await table.RunAsync(table.InMain(() =>
        {
            var replacements = facade.Game.Services.Replacements;
            if (preventCombat) replacements.Register(new PreventAllCombatDamageShield());
            else DamageFunnel.Deal(table.Bob, 1, memnite, bus: replacements, events: facade.EventBus);
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.Equal(preventCombat ? 20 : 19, table.Bob.LifeTotal);
        if (!preventCombat) Assert.Equal(memnite.InstanceId, Assert.Single(noncombat).SourceCard?.InstanceId);
        Assert.Empty(events.Hits);
        Assert.Empty(events.Firings);
        Assert.Empty(events.Draws);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StolenBearersFiringSurvivesLosingTheGrant(bool transferBearer)
    {
        var table = StolenMemnite(out var memnite, out var theft);
        using var facade = table.Facade;
        var adjutant = Find(table, table.Alice, Adjutant);
        var events = new CombatEvents(facade);
        var responded = false;
        await table.RunAsync(_ =>
        {
            if (responded || events.Firings.Count == 0 || table.StackCount == 0) return null;
            responded = true;
            if (transferBearer)
            {
                // CR 110.2. End the original control effect to return Memnite to Bob.
                facade.Game.Services.Effects.Unregister(theft);
                Assert.Same(table.Bob, memnite.Controller);
            }
            else facade.Zones.MoveCardTo(adjutant, ZoneType.Graveyard);
            return null;
        }, maxTurns: 4);

        Assert.Empty(table.Problems);
        Assert.True(responded);
        Assert.Same(table.Bob, memnite.Owner);
        Assert.Equal(2, events.Hits.Count);
        Assert.All(events.Hits, hit => Assert.Same(table.Carol, hit.TargetPlayer));
        Assert.Equal([(memnite, table.Alice)], events.Firings);
        Assert.Equal([table.Alice], events.Draws);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConcessionRemovesOnlyFiringsControlledByTheDepartingSeat(bool controllerLeaves)
    {
        var table = StolenMemnite(out var memnite, out _);
        using var facade = table.Facade;
        var events = new CombatEvents(facade);
        var leaving = controllerLeaves ? table.Alice : table.Bob;
        Task? departure = null;
        table.CancelPrompt = p =>
        {
            if (departure is not null || p.PlayerId != leaving.Id || events.Firings.Count == 0
                || !p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return false;
            departure = facade.ConcedeAsync(leaving.Id);
            return true;
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.True(leaving.HasLost);
        Assert.Equal([(memnite, table.Alice)], events.Firings);
        Assert.Equal(controllerLeaves ? [] : [table.Alice], events.Draws);
        Assert.DoesNotContain(memnite, table.Alice.Zones.Battlefield.GetCards());
    }

    [Theory]
    [InlineData(Adjutant, false)]
    [InlineData(Adjutant, true)]
    [InlineData(Node, false)]
    [InlineData(Node, true)]
    public async Task CopyingUsesPrintedValuesAndIndependentGrants(string grantor, bool copyGrantor)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [grantor, "Memnite", "Grizzly Bears"]),
            new Seat(Battlefield: ["Grizzly Bears"]));
        using var facade = table.Facade;
        var memnite = Find(table, table.Alice, "Memnite");
        var copy = Find(table, copyGrantor ? table.Alice : table.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(facade.Game.Services.Effects, copy,
            copyGrantor ? Find(table, table.Alice, grantor) : memnite);
        var events = new CombatEvents(facade);
        table.Attack.Add(memnite.InstanceId);
        if (!copyGrantor) table.BobAttacks.Add((copy.InstanceId, () => table.Alice.Id));

        await table.RunAsync(_ => null, maxTurns: copyGrantor ? 1 : 2);

        Assert.Empty(table.Problems);
        Assert.Equal(copyGrantor ? grantor : "Memnite", copy.GetEffectiveName());
        Assert.Equal(copyGrantor ? [memnite] : [memnite, copy], events.Hits.Select(e => e.Source));
        var count = copyGrantor ? 2 : 1;
        Assert.Equal(Enumerable.Repeat((memnite, table.Alice), count), events.Firings);
        AssertConsequences(events, grantor, Enumerable.Repeat((memnite, table.Alice), count));
    }

    [Theory]
    [InlineData(Adjutant)]
    [InlineData(Node)]
    public async Task ReturningGrantorAndBearerDoesNotDuplicateRegistrations(string grantor)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [grantor, "Memnite"]), new Seat());
        using var facade = table.Facade;
        var source = Find(table, table.Alice, grantor);
        var memnite = Find(table, table.Alice, "Memnite");
        var oldBearer = memnite.Ref;
        var events = new CombatEvents(facade);
        var baseline = -1;
        table.Attack.Add(memnite.InstanceId);
        await table.RunAsync(table.InStep(StepStateType.PreCombatMain, () =>
        {
            facade.Zones.MoveCardsTo([new(source, ZoneType.Exile), new(memnite, ZoneType.Exile)]);
            baseline = facade.Triggers.RegisteredCount;
            facade.Zones.MoveCardsTo([new(source, ZoneType.Battlefield), new(memnite, ZoneType.Battlefield)]);
            return null;
        }), maxTurns: 3);

        Assert.Empty(table.Problems);
        Assert.NotEqual(oldBearer, memnite.Ref);
        Assert.Same(memnite, Assert.Single(events.Hits).Source);
        Assert.Equal([(memnite, table.Alice)], events.Firings);
        AssertConsequences(events, grantor, [(memnite, table.Alice)]);
        Assert.Equal(baseline + 2, facade.Triggers.RegisteredCount);
        facade.Zones.MoveCardsTo([new(source, ZoneType.Exile), new(memnite, ZoneType.Exile)]);
        Assert.Equal(baseline, facade.Triggers.RegisteredCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrawReplacementSettlesOnce(bool chooseReplacement)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Adjutant, "Memnite"]), new Seat());
        using var facade = table.Facade;
        var memnite = Find(table, table.Alice, "Memnite");
        var events = new CombatEvents(facade);
        table.Attack.Add(memnite.InstanceId);
        var replaced = 0;
        var choices = 0;
        var hadDrawAtChoice = false;
        var replacement = new LambdaReplacement<DrawCardIntent>((i, _) => i.Player == table.Alice,
            (i, _) => chooseReplacement ? i : null,
            (i, _, _) => { replaced++; return ValueTask.FromResult<DrawCardIntent?>(chooseReplacement ? i : null); },
            tag: "Observed replacement");
        table.Observe = p =>
        {
            if (facade.CurrentPhase != StepStateType.CombatDamage || p.ModeOptions is not { Count: 2 }) return;
            choices++;
            hadDrawAtChoice |= events.Draws.Count != 0;
        };

        await table.RunAsync(table.InMain(() =>
        {
            var replacements = facade.Game.Services.Replacements;
            replacements.Register(replacement);
            if (chooseReplacement)
                replacements.Register(new LambdaReplacement<DrawCardIntent>((i, _) => i.Player == table.Alice,
                    (i, _) => i, tag: "Other replacement"));
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.Equal([(memnite, table.Alice)], events.Firings);
        Assert.Equal(1, replaced);
        Assert.Equal(chooseReplacement ? 1 : 0, choices);
        Assert.False(hadDrawAtChoice);
        Assert.Equal(chooseReplacement ? [table.Alice] : [], events.Draws);
    }

    [Theory]
    [InlineData(Adjutant)]
    [InlineData(Node)]
    public async Task RemovingTheGrantorInAnEmptyStackForkDoesNotAffectLiveCombat(string grantor)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [grantor, "Memnite"]), new Seat());
        using var facade = table.Facade;
        var source = Find(table, table.Alice, grantor);
        var memnite = Find(table, table.Alice, "Memnite");
        var events = new CombatEvents(facade);
        table.Attack.Add(memnite.InstanceId);
        SandboxGame? retained = null;
        SandboxGame? removed = null;
        await table.RunAsync(table.InStep(StepStateType.BeginningOfCombat, () =>
        {
            retained = Fork();
            removed = Fork();
            removed.Game.Services.Zones.MoveCardTo(removed.State.CardMap[source.InstanceId], ZoneType.Graveyard);
            return null;
        }));

        Assert.Empty(table.Problems);
        Assert.NotNull(retained);
        Assert.NotNull(removed);
        await AttackInFork(retained, stillGranted: true);
        await AttackInFork(removed, stillGranted: false);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal([(memnite, table.Alice)], events.Firings);
        AssertConsequences(events, grantor, [(memnite, table.Alice)]);

        SandboxGame Fork()
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            var fork = SandboxGame.From(facade.Seats, new GameRandom(1),
                p => p.Id == table.Alice.Id ? script : new ScriptedAgent { PlainAnswers = true });
            var bob = fork.State.PlayerFor(table.Bob);
            script.QueueAttackers(eligible => new CombatPlan([new(eligible.Single(c => c.Name == "Memnite"), bob)]));
            return fork;
        }

        async Task AttackInFork(SandboxGame fork, bool stillGranted)
        {
            var hits = new List<CombatDamageDealtEvent>();
            var draws = new List<CardDrawnEvent>();
            fork.Bus.Subscribe<CombatDamageDealtEvent>(hits.Add);
            fork.Bus.Subscribe<CardDrawnEvent>(draws.Add);
            var alice = fork.State.PlayerFor(table.Alice);
            await fork.ResumeAsync(PhaseStateType.Combat, alice, 1, 1).WaitAsync(HangGuard.Bound);

            var forkBearer = (Permanent)fork.State.CardMap[memnite.InstanceId];
            Assert.Same(forkBearer, Assert.Single(hits).Source);
            Assert.Equal(stillGranted && grantor == Adjutant ? [alice] : [], draws.Select(e => e.Player));
            Assert.Equal(stillGranted && grantor == Node ? 1 : 0, forkBearer.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }

    [Theory]
    [InlineData(Adjutant)]
    [InlineData(Node)]
    public async Task SavingAtPriorityAfterTheHitReplaysTheOrderedFiringsAndConsequences(string grantor)
    {
        const int seed = 4034;
        LiveTable Position() => LiveTable.Create(new Seat(Battlefield: [grantor, "Memnite"]), new Seat());
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var facade = table.Facade;
        var attacks = new[] { Find(table, table.Alice, grantor), Find(table, table.Alice, "Memnite") };
        var original = new CombatEvents(facade);
        var originalPrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = facade.SubscribePrompts(p => originalPrompts.Writer.TryWrite(p));
        await facade.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(seed));
        PromptDto priority;
        while (true)
        {
            priority = await Next(originalPrompts.Reader);
            if (AfterHit(facade, original, priority)) break;
            var attack = priority.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                ? new DeclareAttackersCommand(attacks.Select(c => new AttackerDeclarationDto(c.InstanceId, table.Bob.Id)).ToArray())
                : null;
            await Submit(facade, priority, attack);
        }

        Assert.Equal(2, original.Firings.Count);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;
        var before = State(facade);
        await Submit(facade, priority);
        var settled = await Settle(facade, original, originalPrompts.Reader);
        Assert.Empty(table.Problems);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        CombatEvents? replayed = null;
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade, onFacadeCreated: f =>
        {
            replayed = new CombatEvents(f);
            f.SubscribePrompts(p =>
            {
                if (AfterHit(f, replayed, p)) prompts.Writer.TryWrite(p);
            });
        }).WaitAsync(HangGuard.Bound);
        Assert.NotNull(replayed);
        Assert.Equal(before, State(replay));
        Assert.Equal(settled, await Settle(replay, replayed, prompts.Reader));
        Assert.Equal(original.Firings.Select(f => (f.Source.Name, f.Controller.Name)),
            replayed.Firings.Select(f => (f.Source.Name, f.Controller.Name)));
        Assert.Equal(original.Draws.Select(p => p.Name), replayed.Draws.Select(p => p.Name));
        Assert.Equal(original.Placements.Select(e => (e.Target.Name, e.CounterType, e.Amount)),
            replayed.Placements.Select(e => (e.Target.Name, e.CounterType, e.Amount)));

        static bool AfterHit(GameFacade f, CombatEvents events, PromptDto p) => f.CurrentPhase == StepStateType.CombatDamage
            && events.Hits.Count == 2 && p.ExpectedKinds.Contains(nameof(PassPriorityCommand));
        static Task<PromptDto> Next(ChannelReader<PromptDto> prompts) => prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        static Task Submit(GameFacade f, PromptDto p, GameCommand? command = null) =>
            f.SubmitAsync((command ?? SnapshotReplayTests.NextCommand(f, p)) with { PlayerId = p.PlayerId }).WaitAsync(HangGuard.Bound);
        static string State(GameFacade f) => StateFingerprint.Of(f.Seats, f.LiveStack, f.Triggers.PendingCount);

        static async Task<string> Settle(GameFacade f, CombatEvents events, ChannelReader<PromptDto> prompts)
        {
            while (true)
            {
                var prompt = await Next(prompts);
                if (events.Draws.Count + events.Placements.Count == 2) return State(f);
                await Submit(f, prompt);
            }
        }
    }

    private static LiveTable StolenMemnite(out Permanent memnite, out DefinedEffect theft, string grantor = Adjutant)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [grantor]),
            new Seat(Battlefield: ["Memnite"]), new Seat());
        var bearer = memnite = Find(table, table.Bob, "Memnite");
        theft = ControlEffects.Gain(bearer, table.Alice);
        table.Facade.Game.Services.Effects.Register(theft);
        table.AttackAnswer = p => p.PlayerId == bearer.Controller?.Id
            ? new DeclareAttackersCommand([new AttackerDeclarationDto(bearer.InstanceId, table.Carol.Id)])
            : null;
        return table;
    }

    private static Permanent Find(LiveTable table, Player player, string name) =>
        (Permanent)table.In(player, ZoneType.Battlefield, name);

    private static void AssertConsequences(CombatEvents events, string grantor,
        IEnumerable<(Permanent Bearer, Player Controller)> expected)
    {
        if (grantor == Node)
        {
            Assert.Empty(events.Draws);
            Assert.Equal(expected.Select(e => (e.Bearer, CounterType.PlusOnePlusOne, 1)),
                events.Placements.Select(e => (e.Target, e.CounterType, e.Amount)));
        }
        else
        {
            Assert.Empty(events.Placements);
            Assert.Equal(expected.Select(e => e.Controller), events.Draws);
        }
    }

    private sealed class CombatEvents
    {
        public List<CombatDamageDealtEvent> Hits { get; } = [];
        public List<(Permanent Source, Player Controller)> Firings { get; } = [];
        public List<Player> Draws { get; } = [];
        public List<CounterAddedEvent> Placements { get; } = [];

        public CombatEvents(GameFacade facade)
        {
            facade.EventBus.Subscribe<CombatDamageDealtEvent>(Hits.Add);
            facade.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
            {
                if (e.TriggeringEvent is CombatDamageDealtEvent)
                    Firings.Add(((Permanent)e.Ability.Source, e.Ability.Controller));
            });
            facade.EventBus.Subscribe<CardDrawnEvent>(e =>
            {
                if (facade.CurrentPhase == StepStateType.CombatDamage) Draws.Add(e.Player);
            });
            facade.EventBus.Subscribe<CounterAddedEvent>(Placements.Add);
        }
    }
}
