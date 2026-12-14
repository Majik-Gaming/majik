using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5868 — CR 701.9a, 603.2c: a "whenever you discard" ability watches the discard itself, so a
/// discard that goes to exile (CR 702.35a, 614.1a) still triggers it, and "one or more" triggers once for the
/// cards discarded together, with "that many" counting them.
/// </summary>
public sealed class DiscardTriggersInAGameTests
{
    private const string Mako = "Marauding Mako";
    private const string Chariot = "Cryptcaller Chariot";
    private const string Inti = "Inti, Seneschal of the Sun";
    private const string Investigator = "Hostile Investigator";
    private const string Temper = "Fiery Temper";
    private const string Hollow = "Hollow One";

    // ── Together ────────────────────────────────────────────────────────

    /// <summary>CR 603.2c — two cards discarded together are one event: one trigger, two counters.</summary>
    [Fact]
    [DeckValidation.Validates(Mako, 1)]
    public async Task Mako_TwoCardsDiscardedTogether_TriggerOnceForTwoCounters()
    {
        using var game = new TestGame();
        Stock(game);
        var mako = (Creature)game.Place(game.Alice, Mako);
        var triggers = Fired(game);

        await LootAwayTwo(game, "Memnite", "Grizzly Bears");

        triggers.Should().ContainSingle(t => t == Mako);
        mako.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    /// <summary>Guard: two discards are two events.</summary>
    [Fact]
    public async Task Mako_TwoSeparateDiscards_TriggerTwice()
    {
        using var game = new TestGame();
        Stock(game);
        var mako = (Creature)game.Place(game.Alice, Mako);
        var triggers = Fired(game);
        Hand(game, game.Alice, "Plains");
        var first = Hand(game, game.Alice, "Memnite");
        game.Script(game.Alice).QueueFromHand(first);

        await game.EnterAsync(game.Alice, "Fear of Missing Out");
        await game.ResolveAsync();
        var second = Hand(game, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueFromHand(second);
        await game.EnterAsync(game.Alice, "Fear of Missing Out");
        await game.ResolveAsync();

        triggers.Count(t => t == Mako).Should().Be(2);
        mako.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    [Fact]
    [DeckValidation.Validates(Chariot, 2)]
    public async Task Chariot_TwoCardsDiscardedTogether_TriggerOnceForTwoTappedZombies()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Chariot);
        var triggers = Fired(game);

        await LootAwayTwo(game, "Memnite", "Grizzly Bears");

        triggers.Should().ContainSingle(t => t == Chariot);
        var zombies = Zombies(game.Alice);
        zombies.Should().HaveCount(2);
        zombies.Should().OnlyContain(z => z.IsTapped && z.BasePower == 2 && z.BaseToughness == 2);
    }

    // ── Exiled instead of put into the graveyard ────────────────────────

    /// <summary>CR 702.35a-c, 701.9a — a madness discard is a discard: Inti's second line triggers.</summary>
    [Fact]
    public async Task Inti_AMadnessDiscard_TriggersItsDiscardLine()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Inti);
        var triggers = Fired(game);
        var temper = Hand(game, game.Alice, Temper);
        game.Script(game.Alice).QueueFromHand(temper);

        await game.EnterAsync(game.Alice, "Fear of Missing Out");
        await game.ResolveAsync();

        temper.Zone.Should().Be(ZoneType.Exile);
        temper.RuntimeExileCastIsMadness.Should().BeTrue();
        triggers.Should().ContainSingle(t => t == Inti);
        var exiled = game.Alice.Zones.Exile.GetCards().Where(c => c != temper).Should().ContainSingle().Subject;
        ((Card)exiled).RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public async Task Mako_AMadnessCardAndAnother_TriggerOnceForTwo()
    {
        using var game = new TestGame();
        Stock(game);
        var mako = (Creature)game.Place(game.Alice, Mako);
        var triggers = Fired(game);

        var (temper, memnite) = await LootAwayTwo(game, Temper, "Memnite");

        triggers.Should().ContainSingle(t => t == Mako);
        mako.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        temper.Zone.Should().Be(ZoneType.Exile);
        temper.RuntimeExileCastIsMadness.Should().BeTrue();
        memnite.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>CR 614.1a, 701.9a — Leyline of the Void exiles the cards; they were still discarded.</summary>
    [Fact]
    public async Task Mako_DiscardsReplacedByLeylineOfTheVoid_StillCount()
    {
        using var game = new TestGame();
        Stock(game);
        await game.EnterAsync(game.Bob, "Leyline of the Void");
        var mako = (Creature)game.Place(game.Alice, Mako);
        var triggers = Fired(game);

        var (first, second) = await LootAwayTwo(game, "Memnite", "Grizzly Bears");

        first.Zone.Should().Be(ZoneType.Exile);
        second.Zone.Should().Be(ZoneType.Exile);
        triggers.Should().ContainSingle(t => t == Mako);
        mako.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{1}");
    }

    // ── As a cost ───────────────────────────────────────────────────────

    /// <summary>Guard: CR 701.9a, 702.29d — a discard paid as a cost (cycling, a Blood token) is a discard.</summary>
    [Fact]
    public async Task Mako_DiscardsPaidAsCosts_TriggerEachOnce()
    {
        using var game = new TestGame();
        Stock(game);
        var mako = (Creature)game.Place(game.Alice, Mako);
        var cycled = Hand(game, game.Alice, Mako);
        var memnite = Hand(game, game.Alice, "Memnite");
        var blood = Fx.CreateBlood(game.Alice, game.Services.Zones);
        var triggers = Fired(game);
        var discards = game.Record<DiscardedEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "3");

        (await game.ActivateAsync(game.Alice, cycled.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue(
            string.Join(", ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();

        discards.Should().ContainSingle().Which.ForCycling.Should().BeTrue();
        triggers.Count(t => t == Mako).Should().Be(1);
        mako.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);

        game.Script(game.Alice).QueueFromHand(memnite);
        (await game.ActivateAsync(game.Alice, blood.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        discards.Should().HaveCount(2);
        discards[1].WasCost.Should().BeTrue();
        triggers.Count(t => t == Mako).Should().Be(2);
        mako.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    // ── Cleanup (CR 514.1) ──────────────────────────────────────────────

    [Fact]
    public async Task Mako_TheCleanupDiscard_IsOneEvent()
    {
        using var game = new TestGame();
        Stock(game);
        var mako = (Creature)game.Place(game.Alice, Mako);
        var triggers = Fired(game);
        for (var i = 0; i < 8; i++) Hand(game, game.Alice, "Plains");

        // The turn draws one card, so two are over the maximum hand size.
        await game.RunTurnAsync(game.Alice);

        game.Alice.Zones.Hand.Count.Should().Be(7);
        triggers.Count(t => t == Mako).Should().Be(1);
        mako.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    // ── "Each player discards" (CR 101.4) ───────────────────────────────

    /// <summary>"Whenever one or more players discard" is once in all; "whenever you discard" counts only your
    /// own card of the same event (CR 603.2c, 109.5).</summary>
    [Fact]
    public async Task GeierReach_ThreeSeats_EachAbilityTriggersOnce()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        game.Place(game.Alice, Investigator);
        var bobs = (Creature)game.Place(game.Bob, Mako);
        var carols = (Creature)game.Place(game.Carol, Mako);
        var sanitarium = (Permanent)game.Place(game.Alice, "Geier Reach Sanitarium");
        var triggers = game.Record<TriggeredAbilityTriggeredEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2");

        (await game.ActivateAsync(game.Alice, Loot(sanitarium))).Should().BeTrue();
        await game.ResolveAsync();

        triggers.Select(t => Name(t.Ability)).Should().BeEquivalentTo(Investigator, Mako, Mako);
        Clues(game.Alice).Should().Be(1);
        bobs.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        carols.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    /// <summary>CR 701.9b — two cards at random from the player who is not next in turn.</summary>
    [Fact]
    public async Task KickedTourach_ThreeSeats_OnlyTheDiscardersMakoTriggers()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        var bobs = (Creature)game.Place(game.Bob, Mako);
        var carols = (Creature)game.Place(game.Carol, Mako);
        Hand(game, game.Carol, "Memnite");
        Hand(game, game.Carol, "Plains");
        var triggers = game.Record<TriggeredAbilityTriggeredEvent>();

        await CastKickedTourach(game, game.Carol);

        triggers.Where(t => Name(t.Ability) == Mako).Should().ContainSingle()
            .Which.Ability.Source.Should().BeSameAs(carols);
        carols.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        bobs.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    // ── Inti's attack trigger ───────────────────────────────────────────

    /// <summary>CR 603.5, 603.12 — "you may discard a card" is asked once; then the reflexive trigger, and the
    /// discard line once.</summary>
    [Fact]
    [DeckValidation.Validates(Inti, 1)]
    public async Task Inti_AttackTrigger_AsksOnce_ThenDiscardsAndBuffs()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Inti);
        var attacker = (Creature)game.Place(game.Alice, "Memnite");
        var kept = Hand(game, game.Alice, "Memnite");
        var temper = Hand(game, game.Alice, Temper);
        var triggers = Fired(game);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueFromHand(temper);
        game.Script(game.Alice).QueueTargets([attacker]);
        var seen = new List<(int Counters, bool Trample)>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            seen.Add((attacker.Counters.Count(CounterType.PlusOnePlusOne),
                attacker.ActiveEffects?.Compute(attacker).Keywords.Contains("Trample") == true));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        game.Script(game.Alice).YesNoAsked.Should().ContainSingle();
        seen.Should().Equal((1, true));
        kept.Zone.Should().Be(ZoneType.Hand);
        // The attack trigger and the discard line; the reflexive one is fired by the action (CR 603.12).
        triggers.Count(t => t == Inti).Should().Be(2);
    }

    [Fact]
    public async Task Inti_AttackTrigger_Declined_AsksOnce_AndDoesNothing()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Inti);
        var attacker = (Creature)game.Place(game.Alice, "Memnite");
        var kept = Hand(game, game.Alice, "Memnite");
        var discards = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        game.Script(game.Alice).QueueYesNo(false);

        await game.RunTurnAsync(game.Alice);

        game.Script(game.Alice).YesNoAsked.Should().ContainSingle();
        discards.Should().BeEmpty();
        kept.Zone.Should().Be(ZoneType.Hand);
        attacker.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    // ── Once each turn ──────────────────────────────────────────────────

    /// <summary>Guard: two discards in a turn give one Clue.</summary>
    [Fact]
    public async Task HostileInvestigator_TwoSeparateDiscards_InvestigatesOnce()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Investigator);
        Hand(game, game.Alice, "Plains");

        foreach (var name in new[] { "Memnite", "Grizzly Bears" })
        {
            var card = Hand(game, game.Alice, name);
            game.Script(game.Alice).QueueFromHand(card);
            await game.EnterAsync(game.Alice, "Fear of Missing Out");
            await game.ResolveAsync();
        }

        Clues(game.Alice).Should().Be(1);
    }

    // ── The source leaves before the trigger resolves ───────────────────

    /// <summary>CR 113.7a, 400.7 — Mako bounced in response: the card in hand is a new object and gets no
    /// counters.</summary>
    [Fact]
    public async Task Mako_BouncedWithItsTriggerOnTheStack_PutsNoCounters()
    {
        using var game = new TestGame();
        Stock(game);
        var mako = (Creature)game.Place(game.Alice, Mako);
        var unsummon = Hand(game, game.Bob, "Unsummon");
        game.AddMana(game.Bob, "U");
        var onStack = false;
        WhenOnTheStack(game, game.Bob, Mako, () =>
        {
            onStack = true;
            game.Script(game.Bob).QueueTargets([mako]);
            return new PriorityAction.CastSpell(unsummon, []);
        });

        await LootAwayTwo(game, "Memnite", "Grizzly Bears");

        onStack.Should().BeTrue();
        mako.Zone.Should().Be(ZoneType.Hand);
        mako.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    /// <summary>CR 113.7a, 608.2h — the Chariot bounced in response still creates two tokens.</summary>
    [Fact]
    public async Task Chariot_BouncedWithItsTriggerOnTheStack_StillCreatesTwoZombies()
    {
        using var game = new TestGame();
        Stock(game);
        var chariot = game.Place(game.Alice, Chariot);
        var boomerang = Hand(game, game.Bob, "Boomerang");
        game.AddMana(game.Bob, "UU");
        var onStack = false;
        WhenOnTheStack(game, game.Bob, Chariot, () =>
        {
            onStack = true;
            game.Script(game.Bob).QueueTargets([chariot]);
            return new PriorityAction.CastSpell(boomerang, []);
        });

        await LootAwayTwo(game, "Memnite", "Grizzly Bears");

        onStack.Should().BeTrue();
        chariot.Zone.Should().Be(ZoneType.Hand);
        Zombies(game.Alice).Should().HaveCount(2);
    }

    // ── A copy of the game ──────────────────────────────────────────────

    /// <summary>A discard made in a copied game triggers the copy's Mako once for both cards, and leaves the
    /// live one alone.</summary>
    [Fact]
    public async Task ACopiedGame_BatchesItsOwnDiscard()
    {
        using var game = new TestGame();
        Stock(game);
        var mako = (Creature)game.Place(game.Alice, Mako);
        var charm = Hand(game, game.Alice, "Izzet Charm");
        var memnite = Hand(game, game.Alice, "Memnite");
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);

        var agents = new Dictionary<Player, ScriptedAgent>();
        var fork = SandboxGame.From(game.Players, new GameRandom(1),
            seat => agents[seat] = new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
            var copy = (Creature)fork.State.CardMap[mako.InstanceId];
            var fired = new List<int?>();
            fork.Bus.Subscribe<TriggeredAbilityTriggeredEvent>(e => fired.Add((e.Ability as TriggeredAbility)?.TriggeringAmount));
            StartingMana.AddManaToPool(alice, ManaCost.Parse("UR"));
            agents[alice].QueueFromHand((Card)fork.State.CardMap[memnite.InstanceId]);
            agents[alice].QueueFromHand((Card)fork.State.CardMap[bears.InstanceId]);
            agents[alice].QueueMode(2);
            agents[alice].QueueTargets([]);
            (await fork.Driver.ActAsync(alice, new PriorityAction.CastSpell((Card)fork.State.CardMap[charm.InstanceId], [])))
                .Should().BeTrue();

            await fork.Driver.PriorityRoundAsync();

            fired.Should().Equal(2);
            copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        }

        mako.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        charm.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>A copied game holds the pending trigger's "that many" and resolves its own.</summary>
    [Fact(Skip = "Blocked by Majik-Gaming/majik#5533")]
    public async Task ACopiedGame_KeepsThePendingTriggersAmount()
    {
        using var game = new TestGame();
        Stock(game);
        var mako = (Creature)game.Place(game.Alice, Mako);
        SandboxGame? fork = null;
        var agents = new Dictionary<Player, ScriptedAgent>();
        WhenOnTheStack(game, game.Alice, Mako, () =>
        {
            fork = SandboxGame.From(game.Players, new GameRandom(1),
                seat => agents[seat] = new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            mako.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
            return PriorityAction.Pass;
        });

        await LootAwayTwo(game, "Memnite", "Grizzly Bears");

        mako.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        fork.Should().NotBeNull();
        using (fork!.Driver.Open())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
            var copy = (Creature)fork.State.CardMap[mako.InstanceId];
            copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
            var pending = fork.State.Stack!.GetAll().OfType<TriggeredAbility>().Single();
            pending.TriggeringAmount.Should().Be(2);

            await fork.Driver.PriorityRoundAsync();

            copy.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        }
    }

    // ── Saved and replayed ──────────────────────────────────────────────

    [Fact]
    public async Task ASavedGame_ReplaysTheSameTrigger()
    {
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Izzet Charm", "Memnite", "Grizzly Bears"], Battlefield: ["Island", "Mountain", Mako]),
            new Seat()).Facade;

        using var originalIds = DeterministicIdScope.Push(new DeterministicIdSource(32));
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        var picked = new List<Guid>();
        var makoTriggers = 0;
        original.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e => makoTriggers += Name(e.Ability) == Mako ? 1 : 0);
        using (original.SubscribePrompts(p => prompts.Writer.TryWrite(p)))
        {
            await original.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(32)).WaitAsync(HangGuard.Bound);
            var cast = false;
            while (true)
            {
                var p = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                var alice = p.PlayerId == original.Alice.Id;
                GameCommand answer;
                ICard Held(string name) => original.Alice.Zones.Hand.GetCards().First(c => c.Name == name);
                if (p.ExpectedKinds.Contains(nameof(MulliganCommand))) answer = new MulliganCommand(true);
                else if (p.ExpectedKinds.Contains(nameof(ChooseModeCommand))) answer = new ChooseModeCommand(2);
                else if (p.ManaPayment is not null) answer = new ChooseManaCommand([]);
                else if (p.TriggerOptions is { } options)
                    answer = new OrderTriggersCommand(options.Select(o => o.TriggerId).ToList());
                else if (p.ChoiceView is { } view && p.Label == "choose from hand")
                {
                    var pick = original.Alice.Zones.Hand.GetCards()
                        .First(c => c.Name is "Memnite" or "Grizzly Bears" && !picked.Contains(c.InstanceId));
                    picked.Add(pick.InstanceId);
                    answer = new ChoiceCommand(view.Kind, [pick.InstanceId]);
                }
                else if (alice && !cast && p.LegalActions?.CastableCardIds.Contains(Held("Izzet Charm").InstanceId) == true)
                {
                    cast = true;
                    answer = LiveTable.Cast(Held("Izzet Charm"));
                }
                else if (alice && cast && p.LegalActions is not null && original.LiveStack.Count == 0) break;
                else answer = new PassPriorityCommand();
                await original.SubmitAsync(answer with { PlayerId = p.PlayerId }).WaitAsync(HangGuard.Bound);
            }
        }

        picked.Should().HaveCount(2);
        makoTriggers.Should().Be(1);
        CountersOn(original).Should().Be(2);
        var snapshot = original.SaveSnapshot();

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(32));
        using var replay = await GameFacade.FromSnapshot(snapshot, Position).WaitAsync(HangGuard.Bound);

        CountersOn(replay).Should().Be(2);
        Fingerprint(replay).Should().Be(Fingerprint(original));

        static int CountersOn(GameFacade game) => ((Creature)game.Alice.Zones.Battlefield.GetCards()
            .Single(c => c.Name == Mako)).Counters.Count(CounterType.PlusOnePlusOne);

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
    }

    // ── A player leaves ─────────────────────────────────────────────────

    /// <summary>CR 800.4a, 800.4d — Bob concedes at his discard prompt: Alice and Carol discard together and
    /// the game goes on.</summary>
    [Fact]
    public async Task AConcessionDuringEachPlayerDiscards_TheOthersStillDiscardTogether()
    {
        var t = LiveTable.Create(
            new Seat(Battlefield: ["Geier Reach Sanitarium", "Island", "Island"], Library: ["Plains", "Plains", "Plains"]),
            new Seat(Hand: ["Grizzly Bears"], Library: ["Plains", "Plains"]),
            new Seat(Hand: ["Hill Giant"], Battlefield: [Investigator], Library: ["Plains", "Plains"]));
        using var facade = t.Facade;
        var discards = new List<DiscardedEvent>();
        facade.EventBus.Subscribe<DiscardedEvent>(discards.Add);
        Task? conceded = null;
        t.CancelPrompt = prompt =>
        {
            if (conceded is not null || prompt.Label != "choose from hand" || prompt.PlayerId != t.Bob.Id)
                return false;
            conceded = facade.ConcedeAsync(t.Bob.Id);
            return true;
        };

        await t.RunAsync(t.InMain(() =>
            {
                var sanitarium = (Permanent)t.In(t.Alice, ZoneType.Battlefield, "Geier Reach Sanitarium");
                return new ActivateAbilityCommand(sanitarium.InstanceId, Loot(sanitarium).Id);
            }), maxTurns: 2)
            .WaitAsync(HangGuard.Bound);

        conceded.Should().NotBeNull("Bob was asked what to discard");
        await conceded!.WaitAsync(HangGuard.Bound);
        t.Problems.Should().BeEmpty();
        t.Bob.HasLost.Should().BeTrue();
        discards.Select(d => d.Player).Should().BeEquivalentTo(new[] { t.Alice, t.Carol });
        t.Carol.Zones.Battlefield.GetCards().Count(c => c.HasSubtype(CardSubtype.Clue)).Should().Be(1);
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static void Stock(TestGame game)
    {
        foreach (var seat in game.Players)
            for (var i = 0; i < 12; i++)
                game.Place(seat, "Plains", ZoneType.Library);
    }

    private static Card Hand(TestGame game, Player player, string name) => (Card)game.Place(player, name, ZoneType.Hand);

    private static string? Name(ITriggeredAbility ability) => (ability.Source as ICard)?.Name;

    /// <summary>The source names of the abilities that trigger from now on.</summary>
    private static List<string?> Fired(TestGame game)
    {
        var names = new List<string?>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e => names.Add(Name(e.Ability)));
        return names;
    }

    private static List<Creature> Zombies(Player player) => player.Zones.Battlefield.GetCards()
        .OfType<Creature>().Where(c => c.IsToken && c.Name == "Zombie").ToList();

    private static int Clues(Player player) =>
        player.Zones.Battlefield.GetCards().Count(c => c.HasSubtype(CardSubtype.Clue));

    private static IActivatedAbility Loot(Permanent sanitarium) =>
        sanitarium.Abilities.OfType<IActivatedAbility>().Single(a => a is not ManaAbility);

    /// <summary>At the first priority of <paramref name="seat"/> with a triggered ability of
    /// <paramref name="source"/> on the stack, take <paramref name="act"/>.</summary>
    private static void WhenOnTheStack(TestGame game, Player seat, string source, Func<PriorityAction> act)
    {
        void Queue() => game.Script(seat).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            if (game.Services.Stack.GetAll().OfType<TriggeredAbility>().Any(a => Name(a) == source))
                return act();
            Queue();
            return PriorityAction.Pass;
        });
        Queue();
    }

    /// <summary>Alice casts Izzet Charm's "draw two cards, then discard two cards" mode and discards the two
    /// named cards of her hand.</summary>
    private static async Task<(Card First, Card Second)> LootAwayTwo(TestGame game, string first, string second)
    {
        var charm = Hand(game, game.Alice, "Izzet Charm");
        var one = Hand(game, game.Alice, first);
        var two = Hand(game, game.Alice, second);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UR");
        game.Script(game.Alice).QueueFromHand(one);
        game.Script(game.Alice).QueueFromHand(two);
        game.Script(game.Alice).QueueMode(2);
        // The loot mode's request takes no target; the seat still answers it.
        game.Script(game.Alice).QueueTargets([]);
        (await game.CastAsync(game.Alice, charm)).Should().BeTrue(
            string.Join(", ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();
        return (one, two);
    }

    private static string Quote(TestGame game, Player player, ICard card)
    {
        game.SetTurn(player);
        return Majik.Core.Game.Offering.CastOptions.Candidates(player, game.Context(player))
            .Single(o => o.Card.InstanceId == card.InstanceId && o.Kind == "Normal").ManaCost.ToBraceString();
    }

    private static async Task CastKickedTourach(TestGame game, Player target)
    {
        var tourach = (Creature)game.Place(game.Alice, "Tourach, Dread Cantor", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1BBB");
        game.Script(game.Alice).QueueTargets([target]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(tourach, [],
            AdditionalCosts: [Majik.Core.CardData.Factories.TourachDreadCantorFactory.BuildAdditionalCost(tourach)])))
            .Should().BeTrue();
        await game.ResolveAsync();
    }
}
