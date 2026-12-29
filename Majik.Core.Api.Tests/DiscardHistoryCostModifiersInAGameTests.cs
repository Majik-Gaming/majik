using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Effects;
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
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5654 (#3986 step 7) — CR 601.2f, 701.9a, 702.29a: Hollow One costs {2} less for each card its caster has
/// cycled or discarded this turn. A discard is counted where it is committed, by whatever made it; a cycled
/// card is a discarded card and counts once. Every price is a literal.
/// </summary>
public sealed class DiscardHistoryCostModifiersInAGameTests(ITestOutputHelper output)
{
    private const string Hollow = "Hollow One";

    // ── Through the facade ──────────────────────────────────────────────

    /// <summary>Faithless Looting discards two at once: Hollow One is offered at {1} and one land pays it.</summary>
    [Fact]
    [DeckValidation.Validates(Hollow, 1)]
    public async Task AfterTwoDiscardsAtOnce_IsOfferedAndPaidAtOne()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Faithless Looting", "Plains", "Plains", Hollow], Battlefield: ["Mountain", "Wastes", "Wastes"],
                Library: ["Plains", "Plains", "Plains", "Plains"]),
            new Seat());
        using var facade = t.Facade;
        var offered = new List<string>();
        var paid = new List<string>();
        t.Observe = Watch(t, offered, paid);

        await t.RunAsync(t.InMain(
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Faithless Looting")),
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, Hollow))));

        t.Problems.Should().BeEmpty();
        offered.Should().Equal(["{1}"], "it is not offered at {5} with three lands");
        paid.Should().Equal(["{1}"]);
        t.In(t.Alice, ZoneType.Battlefield, Hollow).Should().NotBeNull();
        Tapped(t.Alice).Should().Be(2, "one land for the Looting, one for Hollow One");
    }

    /// <summary>Two discards and a cycle: Hollow One is free, with no payment to answer and nothing tapped.</summary>
    [Fact]
    public async Task AfterThreeDiscards_IsFree_WithNoPaymentPrompt()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Faithless Looting", "Street Wraith", "Plains", "Plains", Hollow], Battlefield: ["Mountain"],
                Library: ["Plains", "Plains", "Plains", "Plains"]),
            new Seat());
        using var facade = t.Facade;
        var offered = new List<string>();
        var paid = new List<string>();
        t.Observe = Watch(t, offered, paid);

        await t.RunAsync(t.InMain(
            () => new Majik.Core.Api.Commands.ActivateAbilityCommand(
                t.In(t.Alice, ZoneType.Hand, "Street Wraith").InstanceId,
                ((IActivatedAbility)t.In(t.Alice, ZoneType.Hand, "Street Wraith").Abilities.First(a => a is IActivatedAbility)).Id),
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Faithless Looting")),
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, Hollow))));

        t.Problems.Should().BeEmpty();
        offered[^1].Should().Be("{0}");
        paid.Should().BeEmpty();
        t.In(t.Alice, ZoneType.Battlefield, Hollow).Should().NotBeNull();
        Tapped(t.Alice).Should().Be(1, "only the Looting was paid for");
    }

    // ── Each discard, each caster ───────────────────────────────────────

    /// <summary>The row of no discards is the control: it passes on main.</summary>
    [Theory]
    [InlineData(0, "{5}", "5")]
    [InlineData(1, "{3}", "3")]
    [InlineData(2, "{1}", "1")]
    [InlineData(3, "{0}", "")]
    public async Task EachDiscardOfItsCaster_TakesTwoOff(int discards, string price, string mana)
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        for (var i = 0; i < discards; i++) await DiscardOne(game, game.Alice);
        var hollow = Hand(game, game.Alice, Hollow);

        Quote(game, game.Alice, hollow).Should().Be(price);
        Quote(game, game.Bob, Hand(game, game.Bob, Hollow)).Should().Be("{5}", "\"you've\"");
        Quote(game, game.Carol, Hand(game, game.Carol, Hollow)).Should().Be("{5}");

        await Cast(game, game.Alice, hollow, mana);
        hollow.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>CR 702.29a — cycling discards the card: one cycle is one discard, not two.</summary>
    [Fact]
    public async Task ACycledCardCountsOnce_AndADiscardOnTop()
    {
        using var game = NodePilot.Table.New();
        Stock(game);
        var first = Hand(game, game.Alice, Hollow);
        var hollow = Hand(game, game.Alice, Hollow);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2");
        (await game.ActivateAsync(game.Alice, first.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();
        first.Zone.Should().Be(ZoneType.Graveyard);
        Quote(game, game.Alice, hollow).Should().Be("{3}", "its own cycled copy is one card");

        await DiscardOne(game, game.Alice);
        Quote(game, game.Alice, hollow).Should().Be("{1}");
    }

    /// <summary>CR 601.2f, 701.9a — another player's discard, a countered discard spell and a card moved
    /// without being discarded take nothing off; a new turn starts again.</summary>
    [Fact]
    public async Task OnlyACommittedDiscardOfThisTurnCounts()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        var hollow = Hand(game, game.Alice, Hollow);
        var bobsMemnite = Hand(game, game.Bob, "Memnite"); // the card Thoughtseize takes
        var bobs = Hand(game, game.Bob, Hollow);
        var carols = Hand(game, game.Carol, Hollow);

        var seize = Hand(game, game.Alice, "Thoughtseize");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "B");
        (await game.CastAsync(game.Alice, seize, game.Carol)).Should().BeTrue();
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, Hand(game, game.Bob, "Counterspell"), SpellOf(game, seize))).Should().BeTrue();
        await game.ResolveAsync();
        Quote(game, game.Carol, carols).Should().Be("{5}", "the spell was countered");

        game.Services.Zones.MoveCard(Hand(game, game.Alice, "Memnite"), ZoneType.Hand, ZoneType.Exile, game.Alice);
        Quote(game, game.Alice, hollow).Should().Be("{5}", "exiled from hand, not discarded");

        await Cast(game, game.Alice, Hand(game, game.Alice, "Thoughtseize"), "B", game.Bob);
        bobsMemnite.Zone.Should().Be(ZoneType.Graveyard);
        Quote(game, game.Alice, hollow).Should().Be("{5}", "Bob discarded");
        Quote(game, game.Bob, bobs).Should().Be("{3}");
        Quote(game, game.Carol, carols).Should().Be("{5}");

        await game.RunTurnAsync(game.Carol);
        Quote(game, game.Bob, bobs).Should().Be("{5}", "a new turn");
    }

    // ── Where the card goes does not matter ─────────────────────────────

    /// <summary>CR 702.35a — a madness card is discarded into exile and counts once.</summary>
    [Fact]
    public async Task AMadnessCardDiscardedIntoExile_CountsOnce()
    {
        using var game = new TestGame();
        Stock(game);
        var temper = Hand(game, game.Alice, "Fiery Temper");
        var discards = game.Record<DiscardedEvent>();
        await Cast(game, game.Alice, Hand(game, game.Alice, "Thoughtseize"), "B", game.Alice);

        temper.ReachedByMadnessFrom.Should().NotBeNull();
        discards.Should().ContainSingle();
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{3}");
    }

    /// <summary>CR 614.6, 616.1 — two replacements send the card to exile; the player picks one and it is one
    /// discard.</summary>
    [Fact]
    public async Task ADiscardRedirectedByOneOfTwoReplacements_CountsOnce()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        await game.EnterAsync(game.Alice, "Rest in Peace");
        await game.ResolveAsync();
        await game.EnterAsync(game.Bob, "Leyline of the Void");
        var card = Hand(game, game.Alice, "Memnite");
        var discards = game.Record<DiscardedEvent>();
        await Cast(game, game.Alice, Hand(game, game.Alice, "Thoughtseize"), "B", game.Alice);

        card.Zone.Should().Be(ZoneType.Exile);
        discards.Should().ContainSingle();
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{3}");
    }

    /// <summary>CR 614.6 — a discard replaced by nothing never happened; a one-shot replacement that has been
    /// used does not apply to the next card.</summary>
    [Fact]
    public async Task APreventedDiscardCountsNothing_AndTheNextOneCounts()
    {
        using var game = new TestGame();
        Stock(game);
        var kept = Hand(game, game.Alice, "Memnite");
        var gone = Hand(game, game.Alice, "Grizzly Bears");
        game.Services.Replacements.Register<ZoneMoveIntent>(new PreventOneDiscard());
        var discards = game.Record<DiscardedEvent>();
        var looting = Hand(game, game.Alice, "Faithless Looting");
        foreach (var card in game.Alice.Zones.Library.GetCards().Take(2).ToList())
            game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Exile, game.Alice);
        game.Script(game.Alice).QueueFromHand(kept);
        game.Script(game.Alice).QueueFromHand(gone);
        await Cast(game, game.Alice, looting, "R");

        kept.Zone.Should().Be(ZoneType.Hand);
        gone.Zone.Should().Be(ZoneType.Graveyard);
        discards.Should().ContainSingle().Which.Card.Should().BeSameAs(gone);
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{3}");
    }

    // ── Every producer of a discard ─────────────────────────────────────

    /// <summary>Whole hands discarded at once: each player's cards count for that player alone.</summary>
    [Fact]
    public async Task WheelOfFortune_CountsEachPlayersOwnCards()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        Hand(game, game.Alice, "Memnite");
        Hand(game, game.Alice, "Memnite");
        for (var i = 0; i < 3; i++) Hand(game, game.Bob, "Memnite");
        // Wheel of Fortune cannot be cast yet; its effects resolve from the stack.
        game.SetTurn(game.Alice);
        game.PushSpell(game.Alice, game.Place(game.Alice, "Wheel of Fortune", ZoneType.Hand),
            [.. WheelOfFortuneFactory.BuildResolveEffect(game.Players)]);
        await game.ResolveAsync();

        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{1}");
        Quote(game, game.Bob, Hand(game, game.Bob, Hollow)).Should().Be("{0}");
        Quote(game, game.Carol, Hand(game, game.Carol, Hollow)).Should().Be("{5}", "Carol had no cards");
    }

    /// <summary>A card that takes the hand to the graveyard in its own effect body (CR 701.9a).</summary>
    [Fact]
    public async Task BurglarRat_MakesTheOpponentsDiscard()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        Hand(game, game.Bob, "Memnite");
        Hand(game, game.Carol, "Memnite");
        var discards = game.Record<DiscardedEvent>();
        await game.EnterAsync(game.Alice, "Burglar Rat");
        await game.ResolveAsync();

        discards.Should().HaveCount(2);
        Quote(game, game.Bob, Hand(game, game.Bob, Hollow)).Should().Be("{3}");
        Quote(game, game.Carol, Hand(game, game.Carol, Hollow)).Should().Be("{3}");
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{5}");
    }

    /// <summary>"Discard your hand", as a spell's enters trigger and as an activation cost.</summary>
    [Fact]
    public async Task BedlamReveler_CastFromHand_DiscardsTheHand()
    {
        using var game = new TestGame();
        Stock(game);
        Hand(game, game.Alice, "Memnite");
        Hand(game, game.Alice, "Memnite");
        await Cast(game, game.Alice, Hand(game, game.Alice, "Bedlam Reveler"), "6RR");

        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{1}");
    }

    [Fact]
    public async Task BomatCourier_DiscardsTheHandAsACost()
    {
        using var game = new TestGame();
        Stock(game);
        var courier = (Permanent)game.Place(game.Alice, "Bomat Courier");
        Hand(game, game.Alice, "Memnite");
        var discards = game.Record<DiscardedEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "R");
        (await game.ActivateAsync(game.Alice, courier.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();

        discards.Should().ContainSingle().Which.WasCost.Should().BeTrue();
        await game.ResolveAsync();
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{3}");
    }

    [Fact]
    public async Task TersaLightshatter_DiscardsUpToTwo()
    {
        using var game = new TestGame();
        Stock(game);
        var one = Hand(game, game.Alice, "Memnite");
        var two = Hand(game, game.Alice, "Memnite");
        game.Script(game.Alice).QueueFromHand(one);
        game.Script(game.Alice).QueueFromHand(two);
        await game.EnterAsync(game.Alice, "Tersa Lightshatter");
        await game.ResolveAsync();

        one.Zone.Should().Be(ZoneType.Graveyard);
        two.Zone.Should().Be(ZoneType.Graveyard);
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{1}");
    }

    /// <summary>CR 514.1 — the cleanup step's discard down to seven counts, and the turn's end clears it.</summary>
    [Fact]
    public async Task TheCleanupDiscardCounts_UntilTheTurnEnds()
    {
        using var game = new TestGame();
        Stock(game);
        for (var i = 0; i < 7; i++) Hand(game, game.Alice, "Memnite");
        var hollow = Hand(game, game.Alice, Hollow);
        var seen = new List<string>();
        game.Services.EventBus.Subscribe<DiscardedEvent>(_ =>
            seen.Add(CostReduction.TotalCost(hollow, game.Alice, game.Players).ToBraceString()));

        await game.RunTurnAsync(game.Alice);

        seen.Should().Equal(["{3}", "{1}"], "nine cards in hand after the draw: two are discarded");
        await game.RunTurnAsync(game.Bob);
        Quote(game, game.Alice, hollow).Should().Be("{5}", "a new turn");
    }

    // ── The price is locked ─────────────────────────────────────────────

    /// <summary>CR 601.2f-h — a card is discarded for mana while Hollow One is paid for: the total stays what it
    /// was, and the discards count for the next one. No card with such a mana ability is implemented, so the
    /// ability is the test's own, paid through the discard funnel.</summary>
    [Fact]
    public async Task ADiscardMadeToPay_DoesNotLowerThePriceBeingPaid()
    {
        using var game = new TestGame();
        Stock(game);
        await DiscardOne(game, game.Alice);
        var hollow = Hand(game, game.Alice, Hollow);
        var fodder = Hand(game, game.Alice, "Memnite");
        var well = game.Place(game.Alice, new Land("Test Well"));
        well.AddAbility(new ManaAbility(well, game.Alice, ManaCost.Parse("{B}"), () => true,
            p => Fx.DiscardCard(p, fodder, wasCost: true, game.Services.EventBus)) { CostSacrificesOrDiscards = true });
        Quote(game, game.Alice, hollow).Should().Be("{3}");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2");
        game.Script(game.Alice).QueueManaFrom(well);

        (await game.CastAsync(game.Alice, hollow)).Should().BeTrue("{2} floating and {B} pay the locked {3}");

        game.Alice.ManaPool.Total.Should().Be(0);
        fodder.Zone.Should().Be(ZoneType.Graveyard);
        await game.ResolveAsync();
        hollow.Zone.Should().Be(ZoneType.Battlefield);
        game.Leave(well, ZoneType.Graveyard);
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{1}", "two discards this turn");
    }

    /// <summary>CR 734.1 — a discard that paid for an activation which is then reversed is taken back, and so is
    /// its discount. No card pays a discard before a cost that can fail, so the failing cost is the test's own.
    /// Regression guard (passes on main).</summary>
    [Fact]
    public async Task AReversedDiscardCost_LeavesNoDiscount()
    {
        using var game = new TestGame();
        Stock(game);
        var relic = game.Place(game.Alice, new Artifact("Test Relic", "{0}"));
        var card = Hand(game, game.Alice, "Memnite");
        var ability = new ActivatedAbility(relic, game.Alice,
            costs: [new DiscardACardCost { Target = card }, new FailsWhenPaid()], effects: []);
        relic.AddAbility(ability);
        var committed = 0;
        game.Services.EventBus.Subscribe<DiscardedEvent>(_ => committed++);
        game.SetTurn(game.Alice);

        (await game.ActivateAsync(game.Alice, ability)).Should().BeFalse();

        committed.Should().Be(1, "the discard was paid before the other cost failed");
        card.Zone.Should().Be(ZoneType.Hand);
        Quote(game, game.Alice, Hand(game, game.Alice, Hollow)).Should().Be("{5}");
    }

    // ── Copies and control ──────────────────────────────────────────────

    /// <summary>A copy of the game quotes the live history, then its own.</summary>
    [Fact]
    public async Task ACopiedGamePricesAsTheLiveOne_ThenOnItsOwnHistory()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        await DiscardOne(game, game.Alice);
        var hollow = Hand(game, game.Alice, Hollow);
        var spare = Hand(game, game.Alice, "Memnite");
        Quote(game, game.Alice, hollow).Should().Be("{3}");

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent(), game.Services.Stack);
        string InTheFork()
        {
            using var scope = fork.Game.EnterScope();
            var owner = fork.State.PlayerFor(game.Alice);
            var copied = owner.Zones.Hand.CardsView.Single(c => c.InstanceId == hollow.InstanceId);
            return CostReduction.TotalCost(copied, owner, fork.State.Players).ToBraceString();
        }
        InTheFork().Should().Be("{3}");

        await DiscardOne(game, game.Alice);
        Quote(game, game.Alice, hollow).Should().Be("{1}");
        InTheFork().Should().Be("{3}", "the live discard is not the copy's history");
        spare.Zone.Should().NotBe(ZoneType.None);
    }

    /// <summary>"You" is the caster: Ragavan lets Alice cast Bob's Hollow One, and her discards price it.</summary>
    [Fact]
    public async Task AnotherPlayerCastingIt_PaysByTheirOwnDiscards()
    {
        using var game = new TestGame(carol: new());
        var hollow = (Card)game.Place(game.Bob, Hollow, ZoneType.Library); // the top card
        Stock(game);
        // Not through a spell: Tormenting Voice would draw the Hollow One off the top.
        for (var i = 0; i < 2; i++)
            Fx.DiscardCard(game.Bob, Hand(game, game.Bob, "Memnite"), wasCost: false, game.Services.EventBus);
        var ragavan = (Creature)game.Place(game.Alice, "Ragavan, Nimble Pilferer");
        Hand(game, game.Alice, "Memnite");
        var seize = Hand(game, game.Alice, "Thoughtseize");
        var prices = new List<string>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(ragavan, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, context =>
        {
            game.AddMana(game.Alice, "B");
            game.Script(game.Alice).QueueTargets([game.Alice]);
            return new PriorityAction.CastSpell(seize, []);
        });
        // Alice passes once, so the Thoughtseize resolves.
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, _ => new PriorityAction.PassAction());
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PostCombatMain, context =>
        {
            prices.Add(CastOptions.Candidates(game.Alice, context)
                .Single(o => o.Card.InstanceId == hollow.InstanceId).ManaCost.ToBraceString());
            return new PriorityAction.PassAction();
        });

        await game.RunTurnAsync(game.Alice);

        prices.Should().Equal(["{3}"], "Alice's one discard, not Bob's two");
    }

    // ── Cost of a quote ─────────────────────────────────────────────────

    public static TheoryData<int, int, int, string> Boards()
    {
        var boards = new TheoryData<int, int, int, string>();
        foreach (var seats in new[] { 2, 5 })
        foreach (var irrelevant in new[] { 0, 10, 100 })
        foreach (var (spheres, price) in new[] { (0, "{3}"), (1, "{4}"), (10, "{13}") })
            boards.Add(seats, irrelevant, spheres, price);
        return boards;
    }

    /// <summary>A thousand offers quote one price, then one discard is read. The time is printed, not asserted
    /// (#4176).</summary>
    [Theory]
    [MemberData(nameof(Boards))]
    public async Task RepeatedOffersStayEqual_AndTheNextDiscardIsRead(int seats, int irrelevant, int spheres, string before)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new(), erin: new());
        Stock(game);
        await DiscardOne(game, game.Alice);
        foreach (var seat in game.Players)
            for (var i = 0; i < irrelevant; i++)
                game.Place(seat, "Forest");
        for (var i = 0; i < spheres; i++) game.Place(game.Alice, "Sphere of Resistance");
        var hollow = Hand(game, game.Alice, Hollow);
        game.SetTurn(game.Alice);
        var context = game.Context();
        string Price() => CastOptions.Candidates(game.Alice, context)
            .Single(o => o.Card.InstanceId == hollow.InstanceId && o.Kind == "Normal").ManaCost.ToBraceString();

        Benchmark.Within(TimeSpan.MaxValue, () =>
        {
            for (var quote = 0; quote < 1_000; quote++) Price().Should().Be(before);
        }, elapsed => output.WriteLine(
            $"seats={seats} irrelevant={irrelevant} spheres={spheres} ms-per-1000={elapsed.TotalMilliseconds:F2}"));
        Fx.DiscardCard(game.Alice, Hand(game, game.Alice, "Memnite"), wasCost: false, game.Services.EventBus);
        Price().Should().Be(spheres switch { 0 => "{1}", 1 => "{2}", _ => "{11}" });
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static void Stock(TestGame game)
    {
        foreach (var seat in game.Players)
            for (var i = 0; i < 12; i++)
                game.Place(seat, "Plains", ZoneType.Library);
    }

    private static int Tapped(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsTapped);

    private static object SpellOf(TestGame game, ICard card) =>
        game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single(s => ReferenceEquals(s.Card, card));

    private static Card Hand(TestGame game, Player player, string name) => (Card)game.Place(player, name, ZoneType.Hand);

    /// <summary><paramref name="player"/> discards one Memnite to cast Tormenting Voice.</summary>
    private static async Task DiscardOne(TestGame game, Player player)
    {
        var card = Hand(game, player, "Memnite");
        game.Script(player).QueueChoice(options => options.Where(o => ReferenceEquals(o, card)).ToList());
        await Cast(game, player, Hand(game, player, "Tormenting Voice"), "1R");
        game.Script(player).DiscardQueuedAnswers(); // a hand with one card is not asked
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    private static string Quote(TestGame game, Player player, ICard card)
    {
        game.SetTurn(player);
        return CastOptions.Candidates(player, game.Context(player))
            .Single(o => o.Card.InstanceId == card.InstanceId && o.Kind == "Normal").ManaCost.ToBraceString();
    }

    private static async Task Cast(TestGame game, Player player, Card card, string mana, params object[] targets)
    {
        game.SetTurn(player);
        if (mana.Length > 0) game.AddMana(player, mana);
        (await game.CastAsync(player, card, targets)).Should().BeTrue($"{player.Name} pays {{{mana}}} for {card.Name}");
        player.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
    }

    private static Action<PromptDto> Watch(LiveTable t, List<string> offered, List<string> paid) => prompt =>
    {
        if (prompt.PlayerId != t.Alice.Id) return;
        foreach (var option in prompt.LegalActions?.CastOptions ?? [])
            if (option.Kind == "Normal"
                && t.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.InstanceId == option.CardInstanceId)?.Name == Hollow)
                lock (offered)
                    if (offered.Count == 0 || offered[^1] != option.ManaCost) offered.Add(option.ManaCost);
        if (prompt.ManaPayment is { } payment && payment.SourceName == Hollow)
            lock (paid) paid.Add(payment.TotalCost);
    };

    private sealed class FailsWhenPaid : ICost
    {
        public bool SpendsOtherPermanent(object source) => false;
        public string Description => "a cost that cannot be paid after all";
        public bool CanPay(Player player) => true;
        public void Pay(Player player) => throw new InvalidOperationException("it cannot be paid (CR 601.2h)");
    }

    private sealed class PreventOneDiscard : IReplacementEffect<ZoneMoveIntent>
    {
        public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
            intent.FromZone == ZoneType.Hand && intent.ToZone == ZoneType.Graveyard && intent.Card.Name == "Memnite";
        public ZoneMoveIntent? Replace(ZoneMoveIntent intent, IReadOnlyList<object> history) => null;
        public bool OneShot => true;
        public object? Tag => null;
    }
}
