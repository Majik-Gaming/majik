using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5653 (#3986 step 6) — CR 601.2f, 118.7: cost modifiers that read the turn's history. Damping Sphere
/// taxes each other spell the caster has cast this turn; Conduit of Ruin discounts the first creature spell
/// each turn, of any colour; Demilich takes {U} off for each instant and sorcery, and Stormwing Entity
/// {2}{U} off once the caster has cast one. Every price is a literal.
/// </summary>
public sealed class TurnHistoryCostModifiersInAGameTests(ITestOutputHelper output)
{
    private const string Sphere = "Damping Sphere";
    private const string Conduit = "Conduit of Ruin";
    private const string Demilich = "Demilich";
    private const string Stormwing = "Stormwing Entity";

    // ── Through the facade ──────────────────────────────────────────────

    /// <summary>The offer, the mana prompt and the lands paid agree: the first creature spell is {2} less, the
    /// second is not, and the next turn it is {2} less again.</summary>
    [Fact]
    [DeckValidation.Validates(Conduit, 2)]
    public async Task ConduitOfRuin_DiscountsOnlyTheFirstCreatureSpellOfEachTurn()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Grizzly Bears", "Grizzly Bears", "Grizzly Bears"],
                Battlefield: [Conduit, "Forest", "Forest", "Forest", "Forest", "Forest"],
                Library: ["Plains", "Plains", "Plains"]),
            new Seat(Library: ["Plains", "Plains", "Plains"]));
        using var facade = t.Facade;
        var offered = new List<string>();
        var paid = new List<string>();
        t.Observe = Watch(t, "Grizzly Bears", offered, paid);
        ICard Bears() => t.Alice.Zones.Hand.GetCards().First(c => c.Name == "Grizzly Bears");
        int OnBattlefield() => t.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Grizzly Bears");

        await t.RunAsync(prompt => t.AliceTurn && t.IsMain && t.StackCount == 0
            && t.Facade.CurrentTurn switch { 1 => OnBattlefield() < 2, 3 => OnBattlefield() < 3, _ => false }
                ? LiveTable.Cast(Bears()) : null, maxTurns: 3);

        t.Problems.Should().BeEmpty();
        paid.Should().Equal(["{G}", "{1}{G}", "{G}"]);
        offered.Should().ContainInOrder(["{G}", "{1}{G}", "{G}"]);
        OnBattlefield().Should().Be(3);
    }

    /// <summary>Opt is cast, then Stormwing for {1}{U} with two Islands; it enters, scries once and, as a
    /// noncreature spell is cast after it, gets +1/+1 once.</summary>
    [Fact]
    [DeckValidation.Validates(Stormwing, 1)]
    [DeckValidation.Validates(Stormwing, 3)]
    [DeckValidation.Validates(Stormwing, 4)]
    public async Task StormwingEntity_AfterAnInstant_CostsOneAndU_ScriesOnce_AndHasProwess()
    {
        var t = LiveTable.Create(
            new Seat(Hand: ["Opt", Stormwing, "Shock"],
                Battlefield: ["Island", "Island", "Island", "Mountain"],
                Library: ["Plains", "Plains", "Plains", "Plains", "Plains"]),
            new Seat());
        using var facade = t.Facade;
        var offered = new List<string>();
        var paid = new List<string>();
        var scries = new List<int>();
        var watch = Watch(t, Stormwing, offered, paid);
        t.Observe = prompt =>
        {
            watch(prompt);
            // Opt's scry 1 is asked too; only Stormwing's looks at two cards.
            if (prompt.PlayerId == t.Alice.Id && prompt.ScryView is { Count: 2 } scry)
                lock (scries) scries.Add(scry.Count);
        };
        Creature? wing = null;
        // Read while the pump lasts: it ends at cleanup (CR 514.2).
        (int Power, int Toughness)? pumped = null;
        var observe = t.Observe;
        t.Observe = prompt =>
        {
            observe!(prompt);
            if (wing is not null && t.StackCount == 0 && t.Alice.Zones.Graveyard.GetCards().Any(c => c.Name == "Shock"))
                pumped ??= (wing.GetEffectivePower(), wing.GetEffectiveToughness());
        };

        await t.RunAsync(t.InMain(
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Opt")),
            () => LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, Stormwing)),
            () =>
            {
                wing = (Creature)t.In(t.Alice, ZoneType.Battlefield, Stormwing);
                return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Shock"));
            }));

        t.Problems.Should().BeEmpty();
        offered.Should().Contain("{1}{U}");
        paid.Should().Equal(["{1}{U}"]);
        scries.Should().Equal([2], "the Entity's enters trigger scries 2 once");
        pumped.Should().Be((4, 4), "one prowess trigger from Shock, none from the creature itself");
    }

    // ── Damping Sphere: every seat's own history ────────────────────────

    /// <summary>Regression guard (passes on main): the tax follows each caster's own count.</summary>
    [Fact]
    public async Task DampingSphere_EachPlayersOwnSpells_CountedOrNot_WhoeverControlsIt()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        var early = Hand(game, game.Alice, "Shock");
        await Cast(game, game.Alice, early, "R", game.Bob);

        // It arrives after the spell and still counts it (CR 601.2f reads the turn).
        var sphere = (Permanent)game.Place(game.Bob, Sphere);
        var spell = Hand(game, game.Alice, "Shock");
        Quote(game, game.Alice, spell).Should().Be("{1}{R}");
        Quote(game, game.Bob, Hand(game, game.Bob, "Shock")).Should().Be("{R}", "Bob has cast nothing");
        Quote(game, game.Carol, Hand(game, game.Carol, "Shock")).Should().Be("{R}");

        game.Services.Effects.Register(ControlEffects.Gain(sphere, game.Carol));
        Quote(game, game.Alice, spell).Should().Be("{1}{R}", "any player's spell, whoever controls the Sphere");

        var second = (Permanent)game.Place(game.Alice, Sphere);
        Quote(game, game.Alice, spell).Should().Be("{2}{R}", "two Spheres stack");
        game.Leave(second, ZoneType.Graveyard);
        game.Leave(sphere, ZoneType.Graveyard);
        Quote(game, game.Alice, spell).Should().Be("{R}");
    }

    /// <summary>CR 707.10, 701.5a — a copy put on the stack was never cast and a countered spell was. Regression
    /// guard (passes on main).</summary>
    [Fact]
    public async Task DampingSphere_ACounteredSpellCounts_AndACopyOnTheStackDoesNot()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Sphere);
        var bolt = Hand(game, game.Alice, "Lightning Bolt");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "R");
        (await game.CastAsync(game.Alice, bolt, game.Bob)).Should().BeTrue();
        game.AddMana(game.Alice, "1RR");
        (await game.CastAsync(game.Alice, Hand(game, game.Alice, "Reverberate"), SpellOf(game, bolt))).Should().BeTrue();
        game.Script(game.Alice).QueueTargets([game.Bob]); // the copy's target (CR 707.10c)
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(14, "the Bolt and its copy");

        Quote(game, game.Alice, Hand(game, game.Alice, "Shock")).Should().Be("{2}{R}", "two cast, the copy not");

        var third = Hand(game, game.Alice, "Shock");
        game.AddMana(game.Alice, "2R");
        (await game.CastAsync(game.Alice, third, game.Bob)).Should().BeTrue();
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, Hand(game, game.Bob, "Counterspell"), SpellOf(game, third))).Should().BeTrue();
        await game.ResolveAsync();
        game.Bob.LifeTotal.Should().Be(14, "the Shock was countered");
        Quote(game, game.Alice, Hand(game, game.Alice, "Shock")).Should().Be("{3}{R}");
    }

    // ── Conduit of Ruin ─────────────────────────────────────────────────

    /// <summary>CR 601.2f, 109.5 — colored and colorless alike; noncreature spells do not use it up; the first
    /// creature spell counts even countered or cast before the Conduit arrived.</summary>
    [Fact]
    public async Task ConduitOfRuin_TheFirstCreatureSpell_OfAnyColor_WhateverElseWasCast()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        game.Place(game.Alice, Conduit);
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        var construct = Hand(game, game.Alice, "Solemn Simulacrum");
        Quote(game, game.Alice, bears).Should().Be("{G}");
        Quote(game, game.Alice, construct).Should().Be("{2}");
        Quote(game, game.Alice, Hand(game, game.Alice, "Shock")).Should().Be("{R}", "not a creature spell");
        Quote(game, game.Bob, Hand(game, game.Bob, "Grizzly Bears")).Should().Be("{1}{G}", "\"you cast\"");

        await Cast(game, game.Alice, Hand(game, game.Alice, "Shock"), "R", game.Bob);
        Quote(game, game.Alice, bears).Should().Be("{G}", "an instant is not a creature spell");

        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "G");
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue("one mana is exactly the price");
        game.Alice.ManaPool.Total.Should().Be(0);
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, Hand(game, game.Bob, "Counterspell"), SpellOf(game, bears))).Should().BeTrue();
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Graveyard);

        Quote(game, game.Alice, construct).Should().Be("{4}", "a countered creature spell was cast");
        var second = Hand(game, game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "G");
        (await game.CastAsync(game.Alice, second)).Should().BeFalse("one short of {1}{G}");
        game.Alice.EmptyManaPool();
    }

    /// <summary>CR 715.3b — the Adventure half is an instant: it leaves the discount for a creature spell.</summary>
    [Fact]
    public async Task ConduitOfRuin_AnAdventureSpellIsNotACreatureSpell()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Conduit);
        var giant = Hand(game, game.Alice, "Bonecrusher Giant");
        game.SetTurn(game.Alice);
        var stomp = CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Single(o => o.Card.InstanceId == giant.InstanceId && o.Alternative is AdventureAlternativeCost);
        stomp.ManaCost.ToBraceString().Should().Be("{1}{R}", "Stomp is not discounted");
        game.AddMana(game.Alice, "1R");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(giant, [], AlternativeCost: stomp.Alternative)))
            .Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();

        Quote(game, game.Alice, Hand(game, game.Alice, "Grizzly Bears")).Should().Be("{G}");
    }

    /// <summary>CR 109.5, 400.7 — the discount follows control, reads the new controller's own history, stacks,
    /// and ends when the Conduit leaves; a Conduit in hand does not discount itself.</summary>
    [Fact]
    public async Task ConduitOfRuin_FollowsItsControllerAndItsZone()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        await Cast(game, game.Carol, Hand(game, game.Carol, "Memnite"), "");
        var conduit = (Permanent)game.Place(game.Alice, Conduit);
        var spell = Hand(game, game.Alice, "Grizzly Bears");
        Quote(game, game.Alice, Hand(game, game.Alice, Conduit)).Should().Be("{4}", "the one in play discounts it");

        game.Services.Effects.Register(ControlEffects.Gain(conduit, game.Carol));
        Quote(game, game.Alice, spell).Should().Be("{1}{G}", "Alice no longer controls it");
        var carols = Hand(game, game.Carol, "Grizzly Bears");
        Quote(game, game.Carol, carols).Should().Be("{1}{G}", "Carol has already cast a creature spell this turn");
        var bobs = (Permanent)game.Place(game.Bob, Conduit);
        game.Services.Effects.Register(ControlEffects.Gain(bobs, game.Alice));
        var second = (Permanent)game.Place(game.Alice, Conduit);
        Quote(game, game.Alice, Hand(game, game.Alice, Conduit)).Should().Be("{2}", "two stack");
        game.Leave(second, ZoneType.Hand);
        Quote(game, game.Alice, spell).Should().Be("{G}");
        game.Leave(bobs, ZoneType.Graveyard);
        Quote(game, game.Alice, spell).Should().Be("{1}{G}");

        // The turn boundary: Carol's history starts again (CR 500.1).
        await game.RunTurnAsync(game.Bob);
        Quote(game, game.Carol, carols).Should().Be("{G}");
    }

    /// <summary>CR 601.2f-h — the total is locked before the mana is made: the Conduit is sacrificed for it,
    /// and the creature spell still costs {G}.</summary>
    [Fact]
    public async Task ConduitOfRuin_SacrificedToPayTheDiscountedSpell_StillDiscountsIt()
    {
        using var game = new TestGame();
        var conduit = (Permanent)game.Place(game.Alice, Conduit);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        game.Script(game.Alice).QueueManaFrom(altar);
        game.SetTurn(game.Alice);

        (await game.CastAsync(game.Alice, bears)).Should().BeTrue("one mana from the Altar is the whole {G}");
        conduit.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>A copy of the game reads its own copy of the turn's history, as a bot's search does.</summary>
    [Fact]
    public async Task ConduitOfRuin_ACopiedGamePricesAsTheLiveOne_ThenOnItsOwnHistory()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Conduit);
        await Cast(game, game.Alice, Hand(game, game.Alice, "Shock"), "R", game.Bob);
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        Quote(game, game.Alice, bears).Should().Be("{G}");

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent(), game.Services.Stack);
        string InTheFork()
        {
            using var scope = fork.Game.EnterScope();
            var owner = fork.State.PlayerFor(game.Alice);
            var copied = owner.Zones.Hand.CardsView.Single(c => c.InstanceId == bears.InstanceId);
            return CostReduction.TotalCost(copied, owner, fork.State.Players).ToBraceString();
        }
        InTheFork().Should().Be("{G}", "the copy was made after one noncreature spell");

        await Cast(game, game.Alice, Hand(game, game.Alice, "Memnite"), "");
        Quote(game, game.Alice, bears).Should().Be("{1}{G}");
        InTheFork().Should().Be("{G}", "the live cast is not the copy's history");
    }

    /// <summary>A bot's fork, made with no tally handed over, after the turn's first creature spell: it quotes
    /// no discount, as the live game does (an empty tally would quote {G}).</summary>
    [Fact]
    public async Task ConduitOfRuin_ACopiedGameAfterTheFirstCreatureSpell_OffersNoDiscount()
    {
        using var game = new TestGame();
        Stock(game);
        game.Place(game.Alice, Conduit);
        await Cast(game, game.Alice, Hand(game, game.Alice, "Memnite"), "");
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        Quote(game, game.Alice, bears).Should().Be("{1}{G}");

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent(), game.Services.Stack);
        using var scope = fork.Game.EnterScope();
        var owner = fork.State.PlayerFor(game.Alice);
        var copied = owner.Zones.Hand.CardsView.Single(c => c.InstanceId == bears.InstanceId);
        CostReduction.TotalCost(copied, owner, fork.State.Players).ToBraceString()
            .Should().Be("{1}{G}", "the copy starts from the live turn's history");
    }

    // ── Demilich: {U} for each instant and sorcery ──────────────────────

    /// <summary>CR 118.7b-c. Regression guard (passes on main): one blue less for each of the caster's own instant
    /// and sorcery spells, a tax on top, and printed price again next turn.</summary>
    [Fact]
    public async Task Demilich_TakesBlueOff_ForItsCastersInstantsAndSorceriesThisTurn()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        var lich = Hand(game, game.Alice, Demilich);
        Quote(game, game.Alice, lich).Should().Be("{U}{U}{U}{U}");
        await Cast(game, game.Bob, Hand(game, game.Bob, "Shock"), "R", game.Carol);
        await Cast(game, game.Alice, Hand(game, game.Alice, "Memnite"), "");
        Quote(game, game.Alice, lich).Should().Be("{U}{U}{U}{U}", "Bob's instant and Alice's creature do not count");
        await Cast(game, game.Alice, Hand(game, game.Alice, "Shock"), "R", game.Bob);
        await Cast(game, game.Alice, Hand(game, game.Alice, "Divination"), "2U");
        Quote(game, game.Alice, lich).Should().Be("{U}{U}");
        game.Place(game.Bob, "Sphere of Resistance");
        Quote(game, game.Alice, lich).Should().Be("{1}{U}{U}");
        await game.RunTurnAsync(game.Bob);
        Quote(game, game.Alice, lich).Should().Be("{1}{U}{U}{U}{U}");
    }

    // ── Stormwing Entity: {2}{U} once an instant or sorcery was cast ────

    [Fact]
    public void StormwingEntity_IsNotRefused()
    {
        CardImplementation.RefusalOf(Stormwing).Should().BeNull("its deck build is complete (#5653)");
        new EmbeddedCardRepository().IsImplemented(Stormwing).Should().BeTrue();
    }

    [Theory]
    [InlineData("Shock", "R")]
    [InlineData("Divination", "2U")]
    public async Task StormwingEntity_AnInstantOrSorceryOfItsCaster_TakesTwoAndUOff_Once(string first, string mana)
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        var wing = Hand(game, game.Alice, Stormwing);
        Quote(game, game.Alice, wing).Should().Be("{3}{U}{U}");
        await Cast(game, game.Carol, Hand(game, game.Carol, "Shock"), "R", game.Bob);
        await Cast(game, game.Alice, Hand(game, game.Alice, "Memnite"), "");
        Quote(game, game.Alice, wing).Should().Be("{3}{U}{U}", "another player's instant and a creature spell");

        await Cast(game, game.Alice, Hand(game, game.Alice, first), mana, first == "Shock" ? [game.Bob] : []);
        Quote(game, game.Alice, wing).Should().Be("{1}{U}");
        await Cast(game, game.Alice, Hand(game, game.Alice, "Shock"), "R", game.Bob);
        Quote(game, game.Alice, wing).Should().Be("{1}{U}", "a second one does not double it");

        var sphere = game.Place(game.Bob, "Sphere of Resistance");
        Quote(game, game.Alice, wing).Should().Be("{2}{U}", "the tax is added before the reduction (CR 601.2f)");
        game.Leave(sphere, ZoneType.Graveyard);

        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "U");
        (await game.CastAsync(game.Alice, wing)).Should().BeFalse("one short of {1}{U}");
        game.Alice.EmptyManaPool();
        game.AddMana(game.Alice, "1U");
        (await game.CastAsync(game.Alice, wing)).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
        wing.Zone.Should().Be(ZoneType.Battlefield);
        ((Creature)wing).GetEffectivePower().Should().Be(3, "its own spell is a creature spell: no prowess");

        await game.RunTurnAsync(game.Bob);
        Quote(game, game.Alice, Hand(game, game.Alice, Stormwing)).Should().Be("{3}{U}{U}", "a new turn");
    }

    /// <summary>A countered instant was still cast (CR 601.2i).</summary>
    [Fact]
    public async Task StormwingEntity_ACounteredInstantCounts()
    {
        using var game = new TestGame();
        Stock(game);
        var wing = Hand(game, game.Alice, Stormwing);
        var shock = Hand(game, game.Bob, "Shock");
        game.SetTurn(game.Alice);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, shock, game.Alice)).Should().BeTrue();
        game.AddMana(game.Alice, "RR");
        (await game.CastAsync(game.Alice, Hand(game, game.Alice, "Reverberate"), SpellOf(game, shock))).Should().BeTrue();
        game.Script(game.Alice).QueueTargets([game.Bob]); // the copy's target (CR 707.10c)
        await game.ResolveAsync();
        Quote(game, game.Alice, wing).Should().Be("{1}{U}", "Reverberate is an instant Alice cast");

        game.AddMana(game.Alice, "R");
        var own = Hand(game, game.Alice, "Shock");
        (await game.CastAsync(game.Alice, own, game.Bob)).Should().BeTrue();
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, Hand(game, game.Bob, "Counterspell"), SpellOf(game, own))).Should().BeTrue();
        await game.ResolveAsync();
        Quote(game, game.Alice, wing).Should().Be("{1}{U}");
        Quote(game, game.Bob, Hand(game, game.Bob, Stormwing)).Should().Be("{1}{U}", "Bob cast Shock and Counterspell");
    }

    /// <summary>CR 400.7, 701.22 — entering again is a new object with one scry and one prowess; two copies of
    /// the Entity each get their own. Regression guard (passes on main).</summary>
    [Fact]
    public async Task StormwingEntity_EnteringAgain_HasOneProwessTrigger()
    {
        using var game = new TestGame();
        Stock(game);
        var wing = (Creature)await game.EnterAsync(game.Alice, Stormwing);
        await game.ResolveAsync();
        game.Leave(wing, ZoneType.Hand);
        await game.EnterAsync(game.Alice, (Card)wing);
        await game.ResolveAsync();
        await Cast(game, game.Alice, Hand(game, game.Alice, "Shock"), "R", game.Bob);

        wing.GetEffectivePower().Should().Be(4);
        wing.Abilities.OfType<TriggeredAbility>().Count(a => a.KeywordName == "Prowess").Should().Be(1);
    }

    // ── Cost of a quote ─────────────────────────────────────────────────

    /// <summary>2 and 5 seats; 0, 10 and 100 permanents a seat that price nothing; 0, 1 and 10 overlapping
    /// Damping Spheres.</summary>
    public static TheoryData<int, int, int, string> Boards()
    {
        var boards = new TheoryData<int, int, int, string>();
        foreach (var seats in new[] { 2, 5 })
        foreach (var irrelevant in new[] { 0, 10, 100 })
        foreach (var (spheres, price) in new[] { (0, "{1}{G}"), (1, "{2}{G}"), (10, "{11}{G}") })
            boards.Add(seats, irrelevant, spheres, price);
        return boards;
    }

    /// <summary>A thousand offers quote one price, and it is read again when a Sphere leaves. The time is
    /// printed, not asserted (#4176). Regression guard (passes on main).</summary>
    [Theory]
    [MemberData(nameof(Boards))]
    public async Task RepeatedOffersStayEqual_AndARemovedSphereIsRepriced(int seats, int irrelevant, int spheres, string before)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new(), erin: new());
        Stock(game);
        foreach (var seat in game.Players)
            for (var i = 0; i < irrelevant; i++)
                game.Place(seat, "Forest");
        var placed = new List<ICard>();
        for (var i = 0; i < spheres; i++) placed.Add(game.Place(game.Alice, Sphere));
        await Cast(game, game.Alice, Hand(game, game.Alice, "Memnite"), "");
        var bears = Hand(game, game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        var context = game.Context();
        string Price() => CastOptions.Candidates(game.Alice, context)
            .Single(o => o.Card.InstanceId == bears.InstanceId).ManaCost.ToBraceString();

        Benchmark.Within(TimeSpan.MaxValue, () =>
        {
            for (var quote = 0; quote < 1_000; quote++) Price().Should().Be(before);
        }, elapsed => output.WriteLine(
            $"seats={seats} irrelevant={irrelevant} spheres={spheres} ms-per-1000={elapsed.TotalMilliseconds:F2}"));
        if (spheres == 0) return;
        game.Leave(placed[0], ZoneType.Graveyard);
        Price().Should().Be(spheres > 1 ? "{10}{G}" : "{1}{G}");
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static void Stock(TestGame game)
    {
        foreach (var seat in game.Players)
            for (var i = 0; i < 12; i++)
                game.Place(seat, "Plains", ZoneType.Library);
    }

    private static object SpellOf(TestGame game, ICard card) =>
        game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Single(s => ReferenceEquals(s.Card, card));

    private static Card Hand(TestGame game, Player player, string name) => (Card)game.Place(player, name, ZoneType.Hand);

    /// <summary>What <paramref name="player"/> is offered for <paramref name="card"/> in their own main phase.</summary>
    private static string Quote(TestGame game, Player player, ICard card)
    {
        game.SetTurn(player);
        return CastOptions.Candidates(player, game.Context(player))
            .Single(o => o.Card.InstanceId == card.InstanceId && o.Kind == "Normal").ManaCost.ToBraceString();
    }

    /// <summary>A cast paid with exactly <paramref name="mana"/> ("" for none), then resolved.</summary>
    private static async Task Cast(TestGame game, Player player, Card card, string mana, params object[] targets)
    {
        game.SetTurn(player);
        if (mana.Length > 0) game.AddMana(player, mana);
        (await game.CastAsync(player, card, targets)).Should().BeTrue($"{player.Name} pays {{{mana}}} for {card.Name}");
        player.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();
    }

    private static Action<PromptDto> Watch(LiveTable t, string spell, List<string> offered, List<string> paid) => prompt =>
    {
        if (prompt.PlayerId != t.Alice.Id) return;
        foreach (var option in prompt.LegalActions?.CastOptions ?? [])
            if (option.Kind == "Normal"
                && t.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.InstanceId == option.CardInstanceId)?.Name == spell)
                lock (offered)
                    if (offered.Count == 0 || offered[^1] != option.ManaCost) offered.Add(option.ManaCost);
        if (prompt.ManaPayment is { } payment && payment.SourceName == spell)
            lock (paid) paid.Add(payment.TotalCost);
    };
}
