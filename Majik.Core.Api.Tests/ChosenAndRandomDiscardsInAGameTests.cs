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
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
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
/// #5815 — CR 701.9a/b: a discard that the discarding player chooses, or that chance makes, is made by the
/// discard instruction: the card is counted (CR 601.2f), a madness card goes to exile with its cast offered
/// (CR 702.35a-c), replacement effects see the move (CR 614), and the cards of one instruction leave the hand
/// together (CR 603.2c).
/// </summary>
public sealed class ChosenAndRandomDiscardsInAGameTests
{
    private const string Hollow = "Hollow One";
    private const string Temper = "Fiery Temper";

    // ── Chosen ──────────────────────────────────────────────────────────

    [Fact]
    public async Task FearOfMissingOut_ThePlayerChooses_AndAMadnessCardIsExiledWithItsWindow()
    {
        using var game = new TestGame();
        Stock(game);
        var kept = Hand(game, game.Alice, "Memnite");
        var temper = Hand(game, game.Alice, Temper);
        game.Script(game.Alice).QueueFromHand(temper);
        var discards = game.Record<DiscardedEvent>();

        await game.EnterAsync(game.Alice, "Fear of Missing Out");
        await game.ResolveAsync();

        discards.Should().ContainSingle("CR 701.9a: the card is discarded")
            .Which.Should().Match<DiscardedEvent>(e => e.Card == temper && !e.WasCost);
        Window(game, game.Alice, temper);
        kept.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.Count.Should().Be(2, "Memnite, and the card drawn after the discard");
    }

    /// <summary>CR 113.7a, 608.2b — the source leaves in response; its trigger still discards and draws.</summary>
    [Fact]
    public async Task FearOfMissingOut_Bounced_ItsTriggerStillResolves()
    {
        using var game = new TestGame();
        Stock(game);
        var temper = Hand(game, game.Alice, Temper);
        var unsummon = Hand(game, game.Bob, "Unsummon");
        var discards = game.Record<DiscardedEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Bob, "U");
        ICard? fear = null;
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Script(game.Bob).QueueTargets([fear!]);
            return new PriorityAction.CastSpell(unsummon, []);
        });
        game.Script(game.Alice).QueueFromHand(temper);

        fear = await game.EnterAsync(game.Alice, "Fear of Missing Out");
        await game.ResolveAsync();

        fear.Zone.Should().Be(ZoneType.Hand, "Unsummon resolved first");
        discards.Should().ContainSingle().Which.Card.Should().BeSameAs(temper);
        game.Alice.Zones.Hand.Count.Should().Be(2, "the bounced card and the card drawn");
    }

    [Fact]
    [DeckValidation.Validates("Refute", 1)]
    public async Task Refute_ThePlayerChoosesAmongOldAndNewCards()
    {
        using var game = new TestGame();
        Stock(game);
        var temper = Hand(game, game.Alice, Temper);
        var refute = Hand(game, game.Alice, "Refute");
        var memnite = Hand(game, game.Bob, "Memnite");
        game.SetTurn(game.Bob);
        (await game.CastAsync(game.Bob, memnite)).Should().BeTrue();
        game.AddMana(game.Alice, "1UU");
        game.Script(game.Alice).QueueFromHand(temper);

        (await game.CastAsync(game.Alice, refute, SpellOf(game, memnite))).Should().BeTrue();
        await game.ResolveAsync();

        memnite.Zone.Should().Be(ZoneType.Graveyard, "countered");
        Window(game, game.Alice, temper);
        game.Alice.Zones.Hand.Count.Should().Be(1, "the card Refute drew is kept");
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{3}");
    }

    /// <summary>CR 701.9a, 603.2c — both cards leave the hand as one event, before either is announced as
    /// discarded.</summary>
    [Fact]
    public async Task IzzetCharm_DiscardsTwoCardsTogether()
    {
        using var game = new TestGame();
        Stock(game);
        var charm = Hand(game, game.Alice, "Izzet Charm");
        var first = Hand(game, game.Alice, Temper);
        var second = Hand(game, game.Alice, Temper);
        var moves = game.Record<CardMovedEvent>();
        var held = new List<bool>();
        game.Services.EventBus.Subscribe<DiscardedEvent>(_ =>
            held.Add(first.Zone == ZoneType.Hand || second.Zone == ZoneType.Hand));
        game.Script(game.Alice).QueueFromHand(first);
        game.Script(game.Alice).QueueFromHand(second);

        await CastLoot(game, charm);

        Window(game, game.Alice, first);
        Window(game, game.Alice, second);
        var discarded = moves.Where(e => e.Card == first || e.Card == second).ToList();
        discarded.Should().HaveCount(2);
        discarded[0].Simultaneous.Should().NotBeNull().And.BeSameAs(discarded[1].Simultaneous);
        held.Should().Equal([false, false], "both had left the hand when the first was announced");
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{1}");
    }

    /// <summary>A copy of the game holds both madness windows and the discard history, and plays its own.</summary>
    [Fact]
    public async Task ACopiedGameKeepsTheWindows_AndCastingInItLeavesTheLiveCardAlone()
    {
        using var game = new TestGame();
        Stock(game);
        var charm = Hand(game, game.Alice, "Izzet Charm");
        var first = Hand(game, game.Alice, Temper);
        var second = Hand(game, game.Alice, Temper);
        var hollow = Hand(game, game.Alice, Hollow);
        game.Script(game.Alice).QueueFromHand(first);
        game.Script(game.Alice).QueueFromHand(second);
        await CastLoot(game, charm);

        var agents = new Dictionary<Player, ScriptedAgent>();
        var fork = SandboxGame.From(game.Players, new GameRandom(1),
            seat => agents[seat] = new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            var alice = fork.State.PlayerFor(game.Alice);
            var bob = fork.State.PlayerFor(game.Bob);
            fork.Driver.SetPosition(alice, 1, StepStateType.PreCombatMain);
            var copy = (Card)fork.State.CardMap[first.InstanceId];
            var other = (Card)fork.State.CardMap[second.InstanceId];
            copy.Zone.Should().Be(ZoneType.Exile);
            other.RuntimeExileCastIsMadness.Should().BeTrue();
            CostReduction.TotalCost(fork.State.CardMap[hollow.InstanceId], alice, fork.State.Players)
                .ToBraceString().Should().Be("{1}");

            StartingMana.AddManaToPool(alice, ManaCost.Parse("R"));
            agents[alice].QueueTargets([bob]);
            (await fork.Driver.ActAsync(alice, new PriorityAction.CastSpell(copy, [],
                AlternativeCost: new ExileCastAlternativeCost("Madness", copy.RuntimeExileCastCost!)))).Should().BeTrue();
            await fork.Driver.PriorityRoundAsync();

            copy.Zone.Should().Be(ZoneType.Graveyard);
            bob.LifeTotal.Should().Be(17);
        }

        Window(game, game.Alice, first);
        game.Bob.LifeTotal.Should().Be(20);
    }

    // ── "May" ───────────────────────────────────────────────────────────

    /// <summary>CR 608.2d — "you may discard a card": declining discards nothing and draws nothing.</summary>
    [Fact]
    [DeckValidation.Validates("Artist's Talent", 1)]
    public async Task ArtistsTalent_Declined_NothingIsDiscardedOrDrawn()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, "Artist's Talent");
        var temper = Hand(game, game.Alice, Temper);
        var discards = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueYesNo(false);

        await CastBolt(game);

        discards.Should().BeEmpty();
        temper.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.Count.Should().Be(1, "no card was drawn");
    }

    /// <summary>CR 609.3 — "if you do": with no card to discard, saying yes draws nothing.</summary>
    [Fact]
    public async Task ArtistsTalent_AcceptedWithNoCard_DrawsNothing()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, "Artist's Talent");
        var discards = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueYesNo(true);

        await CastBolt(game);

        discards.Should().BeEmpty();
        game.Alice.Zones.Hand.Count.Should().Be(0);
    }

    /// <summary>CR 603.5 — the "may", then the card (CR 701.9a), then "if you do, draw a card".</summary>
    [Fact]
    [DeckValidation.Validates("Artist's Talent", 1)]
    public async Task ArtistsTalent_Accepted_DiscardsThenDraws()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, "Artist's Talent");
        var temper = Hand(game, game.Alice, Temper);
        var kept = Hand(game, game.Alice, "Memnite");
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueFromHand(temper);

        await CastBolt(game);

        Window(game, game.Alice, temper);
        kept.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Hand.Count.Should().Be(2, "Memnite, and the card drawn");
    }

    /// <summary>CR 603.12 — "you may discard a card. When you do": the card is chosen, then the reflexive
    /// trigger is targeted. Inti's own "whenever you discard" line is #5868's.</summary>
    [Fact]
    public async Task Inti_TheChosenCardIsDiscarded_AndTheAttackerGrows()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, "Inti, Seneschal of the Sun");
        var attacker = (Creature)game.Place(game.Alice, "Memnite");
        var kept = Hand(game, game.Alice, "Memnite");
        var temper = Hand(game, game.Alice, Temper);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        game.Script(game.Alice).QueueYesNo(true); // the attack trigger
        game.Script(game.Alice).QueueYesNo(true); // the discard
        game.Script(game.Alice).QueueFromHand(temper);
        game.Script(game.Alice).QueueTargets([attacker]);
        var seen = new List<(int Counters, bool Trample)>();
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ =>
        {
            seen.Add((attacker.Counters.Count(CounterType.PlusOnePlusOne), attacker.ActiveEffects?.Compute(attacker).Keywords.Contains("Trample") == true));
            Window(game, game.Alice, temper);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        seen.Should().Equal((1, true));
        kept.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [DeckValidation.Validates("Mask of Memory", 1)]
    public async Task MaskOfMemory_DrawsTwoOnlyIfAccepted_ThenThePlayerChoosesTheDiscard(bool accept)
    {
        using var game = new TestGame();
        Stock(game);
        var mask = (Permanent)game.Place(game.Alice, "Mask of Memory");
        var bearer = (Creature)game.Place(game.Alice, "Memnite");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1");
        (await game.ActivateAsync(game.Alice, mask.Abilities.OfType<IActivatedAbility>().Single(), bearer))
            .Should().BeTrue();
        await game.ResolveAsync();
        var held = Hand(game, game.Alice, "Grizzly Bears");
        var discards = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(bearer, game.Bob)]));
        game.Script(game.Alice).QueueYesNo(accept);
        game.Script(game.Alice).QueueFromHand(held);

        await game.RunTurnAsync(game.Alice, 3);

        if (accept)
        {
            discards.Should().ContainSingle().Which.Card.Should().BeSameAs(held);
            game.Alice.Zones.Hand.Count.Should().Be(3, "the turn's card and the two the Mask drew");
        }
        else
        {
            discards.Should().BeEmpty();
            held.Zone.Should().Be(ZoneType.Hand);
            game.Alice.Zones.Hand.Count.Should().Be(2);
        }
    }

    [Fact]
    public async Task Wistfulness_DrawsTwo_ThenThePlayerDiscards()
    {
        using var game = new TestGame();
        Stock(game);
        var temper = Hand(game, game.Alice, Temper);
        var wistfulness = Hand(game, game.Alice, "Wistfulness");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UUUUU");
        game.Script(game.Alice).QueueFromHand(temper);

        (await game.CastAsync(game.Alice, wistfulness)).Should().BeTrue();
        await game.ResolveAsync();

        Window(game, game.Alice, temper);
        game.Alice.Zones.Hand.Count.Should().Be(2);
    }

    // ── At random ───────────────────────────────────────────────────────

    /// <summary>CR 701.9b, 101.4 — the targeted opponent's two cards go at random: nobody is asked, they leave
    /// together, and each is a discard.</summary>
    [Fact]
    [DeckValidation.Validates("Tourach, Dread Cantor", 4)]
    public async Task Tourach_TheTargetedOpponentDiscardsTwoAtRandom()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        var memnite = Hand(game, game.Carol, "Memnite");
        var plains = Hand(game, game.Carol, "Plains");
        var moves = game.Record<CardMovedEvent>();
        var discards = game.Record<DiscardedEvent>();
        var asked = Watch(game);

        var tourach = await CastKickedTourach(game, game.Carol);

        discards.Should().HaveCount(2).And.OnlyContain(d => d.Player == game.Carol);
        asked.Should().BeEmpty("a random discard is chosen by no player");
        var left = moves.Where(e => e.Card == memnite || e.Card == plains).ToList();
        left.Should().HaveCount(2);
        left[0].Simultaneous.Should().NotBeNull().And.BeSameAs(left[1].Simultaneous);
        tourach.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2, "once for each card (CR 603.2c)");
        Quote(game, game.Carol, Hand(game, game.Carol, Hollow)).Should().Be("{1}");
        Quote(game, game.Bob, Hand(game, game.Bob, Hollow)).Should().Be("{5}");
    }

    /// <summary>CR 603.4 — "if it was kicked": an unkicked Tourach makes nobody discard.</summary>
    [Fact]
    public async Task Tourach_NotKicked_NobodyDiscards()
    {
        using var game = new TestGame();
        Stock(game);
        Hand(game, game.Bob, "Memnite");
        var tourach = Hand(game, game.Alice, "Tourach, Dread Cantor");
        var discards = game.Record<DiscardedEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1B");

        (await game.CastAsync(game.Alice, tourach)).Should().BeTrue();
        await game.ResolveAsync();

        tourach.Zone.Should().Be(ZoneType.Battlefield);
        discards.Should().BeEmpty();
        game.Bob.Zones.Hand.Count.Should().Be(1);
    }

    /// <summary>CR 702.35a — a madness card discarded at random gives its own player the cast.</summary>
    [Fact]
    public async Task Tourach_MadnessCardsDiscardedAtRandom_GiveTheirOwnerTheWindow()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        var first = Hand(game, game.Carol, Temper);
        var second = Hand(game, game.Carol, Temper);

        await CastKickedTourach(game, game.Carol);

        Window(game, game.Carol, first);
        Window(game, game.Carol, second);
    }

    /// <summary>Guard: the random numbers are used as before, so a seeded game discards the same cards.</summary>
    [Fact]
    public async Task Tourach_ASeededGameDiscardsTheSameCards()
    {
        using var game = new TestGame(carol: new(), seed: 7);
        Stock(game);
        foreach (var name in new[] { "Memnite", "Plains", "Grizzly Bears", "Forest" })
            Hand(game, game.Carol, name);

        await CastKickedTourach(game, game.Carol);

        string.Join(",", game.Carol.Zones.Graveyard.GetCards().Select(c => c.Name)).Should().Be("Plains,Forest", "the cards this seed discarded before #5815");
    }

    // ── Triggers and replacements on the discard ────────────────────────

    /// <summary>CR 603.2, 603.2c — a "whenever you discard" trigger fires once for each card.</summary>
    [Fact]
    public async Task ContainmentConstruct_SeesTheChosenDiscard()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, "Containment Construct");
        var memnite = Hand(game, game.Alice, "Memnite");
        Hand(game, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueFromHand(memnite);
        game.Script(game.Alice).QueueYesNo(true);

        await game.EnterAsync(game.Alice, "Fear of Missing Out");
        await game.ResolveAsync();

        memnite.Zone.Should().Be(ZoneType.Exile);
        memnite.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public async Task ContainmentConstruct_SeesEachOfTwoDiscards()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, "Containment Construct");
        var charm = Hand(game, game.Alice, "Izzet Charm");
        var memnite = Hand(game, game.Alice, "Memnite");
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueFromHand(memnite);
        game.Script(game.Alice).QueueFromHand(bears);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);

        await CastLoot(game, charm);

        memnite.Zone.Should().Be(ZoneType.Exile);
        bears.Zone.Should().Be(ZoneType.Exile);
    }

    /// <summary>CR 603.2c — "whenever you discard one or more cards" triggers once for the two cards one
    /// instruction discards together.</summary>
    [Fact]
    public async Task Inti_TwoCardsDiscardedTogether_TriggerItsDiscardLineOnce()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, "Inti, Seneschal of the Sun");
        var charm = Hand(game, game.Alice, "Izzet Charm");
        var memnite = Hand(game, game.Alice, "Memnite");
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueFromHand(memnite);
        game.Script(game.Alice).QueueFromHand(bears);

        await CastLoot(game, charm);

        memnite.Zone.Should().Be(ZoneType.Graveyard);
        bears.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.Zones.Exile.GetCards().Should().ContainSingle("one trigger exiles one card");
    }

    /// <summary>CR 614.1a — Leyline of the Void sends the card to exile; it is still a discard.</summary>
    [Fact]
    public async Task LeylineOfTheVoid_ReplacesTheChosenDiscard_WhichStillCounts()
    {
        using var game = new TestGame();
        Stock(game);
        await game.EnterAsync(game.Bob, "Leyline of the Void");
        var memnite = Hand(game, game.Alice, "Memnite");
        Hand(game, game.Alice, "Grizzly Bears");
        var discards = game.Record<DiscardedEvent>();
        game.Script(game.Alice).QueueFromHand(memnite);

        await game.EnterAsync(game.Alice, "Fear of Missing Out");
        await game.ResolveAsync();

        memnite.Zone.Should().Be(ZoneType.Exile);
        discards.Should().ContainSingle();
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{3}");
    }

    /// <summary>Guard (passes on main): a discard paid as a cost is a discard too, counted once.</summary>
    [Fact]
    public async Task ADiscardPaidAsACost_IsMarkedSo()
    {
        using var game = new TestGame();
        Stock(game);
        var blood = Fx.CreateBlood(game.Alice, game.Services.Zones);
        var temper = Hand(game, game.Alice, Temper);
        Hand(game, game.Alice, "Memnite");
        var discards = game.Record<DiscardedEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1");
        game.Script(game.Alice).QueueFromHand(temper);

        (await game.ActivateAsync(game.Alice, blood.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();

        discards.Should().ContainSingle().Which.WasCost.Should().BeTrue();
        Window(game, game.Alice, temper);
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{3}");
    }

    // ── A player leaves ─────────────────────────────────────────────────

    /// <summary>CR 800.4a — the player leaves while choosing what to discard: nothing is discarded and the others
    /// play on.</summary>
    [Fact]
    public async Task AConcessionWhileChoosing_DiscardsNothing_AndTheGameGoesOn()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Izzet Charm", "Memnite", "Memnite", "Memnite"], Battlefield: ["Island", "Mountain"],
                Library: ["Plains", "Plains", "Plains", "Plains"]),
            new Seat(Hand: ["Grizzly Bears"], Library: ["Plains", "Plains"]),
            new Seat(Hand: ["Hill Giant"], Library: ["Plains", "Plains"]));
        using var facade = t.Facade;
        t.ModeAnswer = 2;
        var discards = 0;
        facade.EventBus.Subscribe<DiscardedEvent>(_ => discards++);
        Task? conceded = null;
        t.CancelPrompt = prompt =>
        {
            if (conceded is not null || prompt.Label != "choose from hand")
                return false;
            conceded = facade.ConcedeAsync(t.Alice.Id);
            return true;
        };

        await t.RunAsync(
            t.InMain(() => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Izzet Charm"))), maxTurns: 2)
            .WaitAsync(HangGuard.Bound);

        conceded.Should().NotBeNull("Alice was asked what to discard");
        await conceded!.WaitAsync(HangGuard.Bound);
        t.Problems.Should().BeEmpty();
        t.Alice.HasLost.Should().BeTrue();
        discards.Should().Be(0);
        t.BobHadATurn.Should().BeTrue();
        t.Bob.Zones.Hand.GetCards().Should().Contain(c => c.Name == "Grizzly Bears");
        t.Carol.Zones.Hand.GetCards().Should().Contain(c => c.Name == "Hill Giant");
    }

    // ── Saved and replayed ──────────────────────────────────────────────

    /// <summary>A chosen discard is a seat's answer: it is in the game's record and replays to the same
    /// game.</summary>
    [Fact]
    public async Task ChosenDiscard_ReplaysFromItsRecordedAnswer()
    {
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Izzet Charm", Temper], Battlefield: ["Island", "Mountain"]),
            new Seat()).Facade;

        using var originalIds = DeterministicIdScope.Push(new DeterministicIdSource(31));
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        ICard Held(string name) => original.Alice.Zones.Hand.GetCards().First(c => c.Name == name);
        Guid chosen = default;
        using (original.SubscribePrompts(p => prompts.Writer.TryWrite(p)))
        {
            await original.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(31)).WaitAsync(HangGuard.Bound);
            var cast = false;
            while (true)
            {
                var p = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                var alice = p.PlayerId == original.Alice.Id;
                GameCommand answer;
                if (p.ExpectedKinds.Contains(nameof(MulliganCommand))) answer = new MulliganCommand(true);
                else if (p.ExpectedKinds.Contains(nameof(ChooseModeCommand))) answer = new ChooseModeCommand(2);
                else if (p.ManaPayment is not null) answer = new ChooseManaCommand([]);
                else if (p.ChoiceView is { } view && p.Label == "choose from hand")
                {
                    var pick = chosen == default ? Held(Temper) : original.Alice.Zones.Hand.GetCards().First(c => c.InstanceId != chosen);
                    if (chosen == default) chosen = pick.InstanceId;
                    answer = new ChoiceCommand(view.Kind, [pick.InstanceId]);
                }
                else if (alice && !cast && p.LegalActions?.CastableCardIds.Contains(Held("Izzet Charm").InstanceId) == true)
                {
                    cast = true;
                    answer = LiveTable.Cast(Held("Izzet Charm"));
                }
                // Izzet Charm has resolved and Alice has priority again.
                else if (alice && cast && p.LegalActions is not null && original.LiveStack.Count == 0) break;
                else answer = new PassPriorityCommand();
                await original.SubmitAsync(answer with { PlayerId = p.PlayerId }).WaitAsync(HangGuard.Bound);
            }
        }

        var snapshot = original.SaveSnapshot();
        snapshot.Log.Select(l => l.Command).OfType<ChoiceCommand>()
            .Should().Contain(c => c.SelectedInstanceIds.Contains(chosen), "the discard is an answer of the record");

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(31));
        using var replay = await GameFacade.FromSnapshot(snapshot, Position).WaitAsync(HangGuard.Bound);

        replay.Alice.Zones.Exile.GetCards().Select(c => c.Name).Should().Equal(Temper);
        Fingerprint(replay).Should().Be(Fingerprint(original));

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static void Stock(TestGame game)
    {
        foreach (var seat in game.Players)
            for (var i = 0; i < 12; i++)
                game.Place(seat, "Plains", ZoneType.Library);
    }

    private static Card Hand(TestGame game, Player player, string name) => (Card)game.Place(player, name, ZoneType.Hand);

    private static object SpellOf(TestGame game, ICard card) =>
        game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single(s => ReferenceEquals(s.Card, card));

    /// <summary>The card is in exile and its owner is offered the madness cast (CR 702.35a-c).</summary>
    private static void Window(TestGame game, Player owner, Card card)
    {
        card.Zone.Should().Be(ZoneType.Exile, "CR 702.35a: a madness card is discarded into exile");
        card.RuntimeExileCastAllowedCaster.Should().BeSameAs(owner);
        card.RuntimeExileCastIsMadness.Should().BeTrue();
        CastOptions.Candidates(owner, game.Context(owner)).Should().Contain(o => o.Card.InstanceId == card.InstanceId);
    }

    private static string Quote(TestGame game, Player player, ICard card)
    {
        game.SetTurn(player);
        return CastOptions.Candidates(player, game.Context(player))
            .Single(o => o.Card.InstanceId == card.InstanceId && o.Kind == "Normal").ManaCost.ToBraceString();
    }

    /// <summary>Alice casts Izzet Charm's "draw two cards, then discard two cards" mode.</summary>
    private static async Task CastLoot(TestGame game, Card charm)
    {
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "UR");
        game.Script(game.Alice).QueueMode(2);
        // The loot mode's request takes no target; the seat still answers it.
        game.Script(game.Alice).QueueTargets([]);
        (await game.CastAsync(game.Alice, charm)).Should().BeTrue(
            string.Join(", ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();
    }

    private static async Task CastBolt(TestGame game)
    {
        var bolt = Hand(game, game.Alice, "Lightning Bolt");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static async Task<Creature> CastKickedTourach(TestGame game, Player target)
    {
        var tourach = (Creature)game.Place(game.Alice, "Tourach, Dread Cantor", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1BBB");
        game.Script(game.Alice).QueueTargets([target]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(tourach, [],
            AdditionalCosts: [Majik.Core.CardData.Factories.TourachDreadCantorFactory.BuildAdditionalCost(tourach)])))
            .Should().BeTrue();
        await game.ResolveAsync();
        return tourach;
    }

    /// <summary>The seats asked to choose a card of their hand from now on.</summary>
    private static List<Player> Watch(TestGame game)
    {
        var asked = new List<Player>();
        foreach (var player in game.Players)
            game.Script(player).QueueFromHand(hand =>
            {
                asked.Add(player);
                return hand[0];
            });
        return asked;
    }
}
