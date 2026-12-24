using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Dungeons;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.Multiplayer.DungeonTestKit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// Lost Mine of Phandelver, Dungeon of the Mad Mage and Tomb of Annihilation (CR 309) in real games of
/// three seats. Every seat owns them from the game's setup.
/// </summary>
public sealed class PrintedDungeonTests
{
    private static readonly string[] Deck =
    [
        "Forest", "Mountain", "Island", "Plains", "Swamp", "Forest", "Mountain", "Island", "Plains", "Swamp",
        "Forest", "Mountain", "Island", "Plains", "Swamp", "Forest", "Mountain", "Island", "Plains", "Swamp",
    ];

    // ── Choosing a dungeon (CR 701.49a) ─────────────────────────────────

    [Fact]
    public async Task VentureOffersTheThreeDungeonsAndACompletedOneAgain()
    {
        using var table = Table();
        var alice = table.Alice;
        var asked = VentureQuestions(table);
        var completed = table.Record<DungeonCompletedEvent>();

        await EnterAsync(table, alice, DungeonCatalog.Tomb);
        Assert.Equal(["Lost Mine of Phandelver", "Dungeon of the Mad Mage", "Tomb of Annihilation"], Assert.Single(asked));
        Assert.Equal("Trapped Entry", Room(alice));

        // Veils of Fear, Sandfall Cell, Cradle: nobody has a card or a permanent to give.
        await ToAsync(table, alice, "Veils of Fear");
        await ToAsync(table, alice, "Sandfall Cell");
        await ToAsync(table, alice, "Cradle of the Death God");
        Assert.Single(completed);
        Assert.Equal(["Tomb of Annihilation"], alice.Venture.Completed);

        // CR 309.2 — a completed dungeon is outside the game again.
        asked.Clear();
        await EnterAsync(table, alice, DungeonCatalog.Tomb);
        Assert.Equal(["Lost Mine of Phandelver", "Dungeon of the Mad Mage", "Tomb of Annihilation"], Assert.Single(asked));
        Assert.Equal(("Tomb of Annihilation", "Trapped Entry"), (alice.Venture.Current?.Definition.Name, Room(alice)));
    }

    [Fact]
    public async Task TakingTheInitiativeInTheLostMineAdvancesInItAndNeverEntersUndercity()
    {
        using var table = Table();
        var alice = table.Alice;
        KeepOnTop(table, alice);
        await EnterAsync(table, alice, DungeonCatalog.LostMine);

        table.Script(alice).QueueMode(1);
        using (table.Game.EnterScope()) Assert.True(table.Game.TakeInitiative(alice));
        await table.ResolveAsync();

        Assert.Equal(("Lost Mine of Phandelver", "Mine Tunnels"), (alice.Venture.Current?.Definition.Name, Room(alice)));
    }

    // ── Lost Mine of Phandelver ─────────────────────────────────────────

    [Fact]
    public async Task LostMineThroughTheGoblinLairAndTheStoreroom()
    {
        using var table = Table();
        var (alice, bob) = (table.Alice, table.Bob);
        var theirs = Creature(table, bob, "Theirs");
        var completed = table.Record<DungeonCompletedEvent>();

        // Cave Entrance: scry 1.
        var top = Top(alice);
        table.Script(alice).QueueScryDecision(new ScryAction.ScryDecision([top], []));
        await EnterAsync(table, alice, DungeonCatalog.LostMine);
        Assert.Same(top, alice.Zones.Library.GetCards().Last());

        // Goblin Lair: a 1/1 red Goblin.
        await ToAsync(table, alice, "Goblin Lair");
        var goblin = Assert.Single(alice.Zones.Battlefield.GetCards().OfType<Creature>());
        Assert.Equal(("Goblin Token", 1, 1, true), (goblin.Name, goblin.Power, goblin.Toughness, goblin.IsToken));
        Assert.True(goblin.HasSubtype(CardSubtype.Goblin));
        Assert.Equal([ManaColor.Red], CardColors.GetColors(goblin));

        // Storeroom: a +1/+1 counter on target creature, any player's.
        table.Script(alice).QueueTargets([theirs]);
        await ToAsync(table, alice, "Storeroom");
        Assert.Equal(1, theirs.Counters.Count(CounterType.PlusOnePlusOne));

        // Temple of Dumathoin: draw a card.
        var hand = alice.Zones.Hand.Count;
        await ToAsync(table, alice, "Temple of Dumathoin");
        Assert.Equal(hand + 1, alice.Zones.Hand.Count);
        Assert.Same(alice, Assert.Single(completed).Player);
        Assert.Equal(["Lost Mine of Phandelver"], alice.Venture.Completed);
        Assert.Null(alice.Venture.Current);
    }

    [Fact]
    public async Task LostMineThroughTheMineTunnelsAndTheFungiCavern()
    {
        using var table = Table();
        var (alice, bob) = (table.Alice, table.Bob);
        var theirs = table.Place(bob, new Creature("Theirs", "1", 5, 5));
        KeepOnTop(table, alice);
        await EnterAsync(table, alice, DungeonCatalog.LostMine);

        // Mine Tunnels: a Treasure.
        await ToAsync(table, alice, "Mine Tunnels");
        Assert.Equal("Treasure Token", Assert.Single(alice.Zones.Battlefield.GetCards()).Name);

        // Fungi Cavern: -4/-0 until your next turn.
        table.Script(alice).QueueTargets([theirs]);
        await ToAsync(table, alice, "Fungi Cavern");
        Assert.Equal((1, 5), (theirs.Power, theirs.Toughness));

        await ToAsync(table, alice, "Temple of Dumathoin");
        Assert.Equal(["Lost Mine of Phandelver"], alice.Venture.Completed);

        // It lasts through the opponents' turns and ends as Alice's next turn begins.
        table.Script(bob).QueueAttackers(new CombatPlan([]));
        await table.RunTurnAsync(bob);
        Assert.Equal(1, theirs.Power);
        await table.RunTurnAsync(alice, turn: 4);
        Assert.Equal(5, theirs.Power);
    }

    [Theory]
    [InlineData("Goblin Lair")]
    [InlineData("Mine Tunnels")]
    public async Task TheDarkPoolDrainsEachOpponent(string through)
    {
        using var table = Table();
        var alice = table.Alice;
        KeepOnTop(table, alice);
        await EnterAsync(table, alice, DungeonCatalog.LostMine);
        await ToAsync(table, alice, through);

        await ToAsync(table, alice, "Dark Pool");

        Assert.Equal((21, 19, 19), (alice.LifeTotal, table.Bob.LifeTotal, table.Carol.LifeTotal));
        await ToAsync(table, alice, "Temple of Dumathoin");
        Assert.Equal(["Lost Mine of Phandelver"], alice.Venture.Completed);
    }

    // ── Dungeon of the Mad Mage ─────────────────────────────────────────

    [Fact]
    public async Task MadMageThroughTheBazaarAndTheRunestoneCaverns()
    {
        using var table = Table();
        var alice = table.Alice;

        // Yawning Portal: gain 1.
        await EnterAsync(table, alice, DungeonCatalog.MadMage);
        Assert.Equal(21, alice.LifeTotal);

        // Dungeon Level: scry 1.
        var top = Top(alice);
        table.Script(alice).QueueScryDecision(new ScryAction.ScryDecision([top], []));
        await ToAsync(table, alice, "Dungeon Level");
        Assert.Same(top, alice.Zones.Library.GetCards().Last());

        // Goblin Bazaar: a Treasure.
        await ToAsync(table, alice, "Goblin Bazaar");
        Assert.Equal("Treasure Token", Assert.Single(alice.Zones.Battlefield.GetCards()).Name);

        // Lost Level: scry 2.
        var two = alice.Zones.Library.GetCards().Take(2).ToList();
        table.Script(alice).QueueScryDecision(new ScryAction.ScryDecision(two, []));
        await ToAsync(table, alice, "Lost Level");
        Assert.Equal(two, alice.Zones.Library.GetCards().TakeLast(2));

        // Runestone Caverns: exile the top two; they may be played.
        var exiled = Stack(table, alice, ["Forest", "Grizzly Bears"]);
        var (forest, bears) = (exiled[0], exiled[1]);
        await ToAsync(table, alice, "Runestone Caverns");
        Assert.All(exiled, card => Assert.Equal(ZoneType.Exile, card.Zone));
        Assert.DoesNotContain(Offered(table, table.Bob), cast => cast.Card == bears);

        // With no time limit: after a round of turns the cards are still hers to play.
        await table.RunTurnAsync(table.Bob);
        await table.RunTurnAsync(table.Carol, turn: 3);
        table.SetTurn(alice, turn: 4);
        Assert.True(await table.ActAsync(alice, new PriorityAction.PlayLand(forest)));
        Assert.Equal(ZoneType.Battlefield, forest.Zone);
        table.AddMana(alice, "{G}{G}");
        var cast = Assert.Single(Offered(table, alice), c => c.Card == bears);
        Assert.True(await table.ActAsync(alice, new PriorityAction.CastSpell(bears, [], AlternativeCost: cast.Cost)));
        await table.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, bears.Zone);

        // Deep Mines: scry 3.
        var three = alice.Zones.Library.GetCards().Take(3).ToList();
        table.Script(alice).QueueScryDecision(new ScryAction.ScryDecision(three, []));
        await ToAsync(table, alice, "Deep Mines");
        Assert.Equal(three, alice.Zones.Library.GetCards().TakeLast(3));

        // Mad Wizard's Lair: cast one of the three without paying its mana cost.
        var drawn = Stack(table, alice, ["Hill Giant", "Forest", "Elvish Mystic"]);
        var (giant, mystic) = (drawn[0], drawn[2]);
        var revealed = table.Record<CardRevealedEvent>();
        IReadOnlyList<ICard>? eligible = null;
        table.Script(alice).QueueFromRevealed((_, offered) =>
        {
            eligible = offered;
            return giant;
        });
        await ToAsync(table, alice, "Mad Wizard's Lair");

        Assert.Equal(drawn, revealed.Select(e => e.Card));
        Assert.Equal([giant, mystic], eligible);
        Assert.Equal(ZoneType.Battlefield, giant.Zone);
        Assert.Equal(ZoneType.Hand, mystic.Zone);
        Assert.Equal(ZoneType.Hand, drawn[1].Zone);
        Assert.Equal(["Dungeon of the Mad Mage"], alice.Venture.Completed);
        Assert.Null(alice.Venture.Current);
    }

    [Fact]
    public async Task MadMageThroughTheTwistedCavernsAndMuiralsGraveyard()
    {
        using var table = Table();
        var (alice, bob) = (table.Alice, table.Bob);
        var theirs = Creature(table, bob, "Theirs");
        var free = Creature(table, bob, "Free");
        await EnterAsync(table, alice, DungeonCatalog.MadMage);
        await ScryToAsync(table, alice, "Dungeon Level", 1);

        // Twisted Caverns: target creature can't attack until your next turn.
        table.Script(alice).QueueTargets([theirs]);
        await ToAsync(table, alice, "Twisted Caverns");
        await ScryToAsync(table, alice, "Lost Level", 2);

        // Muiral's Graveyard: two 1/1 black Skeletons, at once.
        var together = table.Record<CardsMovedTogetherEvent>();
        await ToAsync(table, alice, "Muiral's Graveyard");
        var skeletons = alice.Zones.Battlefield.GetCards().OfType<Creature>().ToList();
        Assert.Equal(2, skeletons.Count);
        Assert.All(skeletons, s => Assert.Equal(("Skeleton Token", 1, 1, true), (s.Name, s.Power, s.Toughness, s.IsToken)));
        Assert.All(skeletons, s => Assert.Equal([ManaColor.Black], CardColors.GetColors(s)));
        Assert.Equal(2, Assert.Single(together).Moves.Moves.Count);

        await ScryToAsync(table, alice, "Deep Mines", 3);

        // Mad Wizard's Lair, casting none.
        var drawn = Stack(table, alice, ["Hill Giant", "Grizzly Bears", "Elvish Mystic"]);
        table.Script(alice).QueueFromRevealed((ICard?)null);
        await ToAsync(table, alice, "Mad Wizard's Lair");
        Assert.All(drawn, card => Assert.Equal(ZoneType.Hand, card.Zone));
        Assert.Equal(["Dungeon of the Mad Mage"], alice.Venture.Completed);

        // CR 508.1c — on Bob's turn the creature can't attack; it can once Alice's turn has begun.
        IReadOnlyList<Permanent>? canAttack = null;
        table.Script(bob).QueueAttackers(eligible =>
        {
            canAttack = eligible;
            return new CombatPlan([]);
        });
        await table.RunTurnAsync(bob);
        Assert.Equal([free], canAttack);

        await table.RunTurnAsync(alice, turn: 4);
        table.Script(bob).QueueAttackers(eligible =>
        {
            canAttack = eligible;
            return new CombatPlan([]);
        });
        await table.RunTurnAsync(bob, turn: 5);
        Assert.Contains(theirs, canAttack!);
    }

    [Fact]
    public async Task TheMadWizardsLairAsksNothingWhenNothingCanBeCast()
    {
        using var table = Table();
        var alice = table.Alice;
        await ToDeepMinesAsync(table, alice);
        var drawn = Stack(table, alice, ["Forest", "Mountain", "Island"]);
        var asked = 0;
        table.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is ChooseOne<ICard> { Context.Reason: DecisionReason.FromRevealed }) asked++;
        };

        await ToAsync(table, alice, "Mad Wizard's Lair");

        Assert.Equal(0, asked);
        Assert.All(drawn, card => Assert.Equal(ZoneType.Hand, card.Zone));
    }

    [Fact]
    public async Task TheMadWizardsLairCastsATargetedSpellDuringTheAbility()
    {
        using var table = Table();
        var (alice, bob) = (table.Alice, table.Bob);
        await ToDeepMinesAsync(table, alice);
        var bolt = Stack(table, alice, ["Lightning Bolt", "Forest", "Island"])[0];
        table.Script(alice).QueueFromRevealed(bolt);
        table.Script(alice).QueueTargets([bob]);

        await ToAsync(table, alice, "Mad Wizard's Lair");

        Assert.Equal(ZoneType.Graveyard, bolt.Zone);
        Assert.Equal(17, bob.LifeTotal);
    }

    [Fact]
    public async Task TheMadWizardsLairCastsAnAdventureFromTheHand()
    {
        using var table = Table();
        var (alice, bob) = (table.Alice, table.Bob);
        await ToDeepMinesAsync(table, alice);
        var giant = Stack(table, alice, ["Bonecrusher Giant", "Forest", "Island"])[0];
        table.Script(alice).QueueFromRevealed(giant);
        // Stomp, not the creature.
        table.Script(alice).QueueMode(1);
        table.Script(alice).QueueTargets([bob]);

        await ToAsync(table, alice, "Mad Wizard's Lair");

        Assert.Equal(ZoneType.Exile, giant.Zone);
        Assert.Equal(18, bob.LifeTotal);
    }

    /// <summary>CR 400.7: the creature that returns is another object.</summary>
    [Fact]
    public async Task TheTwistedCavernsDoNotHoldACreatureThatLeftAndCameBack()
    {
        using var table = Table();
        var (alice, bob) = (table.Alice, table.Bob);
        var theirs = Creature(table, bob, "Theirs");
        await EnterAsync(table, alice, DungeonCatalog.MadMage);
        await ScryToAsync(table, alice, "Dungeon Level", 1);
        table.Script(alice).QueueTargets([theirs]);
        await ToAsync(table, alice, "Twisted Caverns");
        Assert.True(HeldFromAttacking(theirs));

        table.Leave(theirs, ZoneType.Exile);
        table.Enter(bob, theirs);

        Assert.False(HeldFromAttacking(theirs));
    }

    /// <summary>CR 118.6: "you may play them" gives no way to cast a card with no mana cost.</summary>
    [Fact]
    public async Task TheRunestoneCavernsDoNotLetACardWithNoManaCostBeCast()
    {
        using var table = Table();
        var alice = table.Alice;
        await EnterAsync(table, alice, DungeonCatalog.MadMage);
        await ScryToAsync(table, alice, "Dungeon Level", 1);
        await ToAsync(table, alice, "Goblin Bazaar");
        await ScryToAsync(table, alice, "Lost Level", 2);
        var exiled = Stack(table, alice, ["Ancestral Vision", "Grizzly Bears"]);
        var (vision, bears) = (exiled[0], exiled[1]);
        await ToAsync(table, alice, "Runestone Caverns");

        // A main phase of hers with an empty stack: timing allows a sorcery (CR 307.1).
        table.SetTurn(alice, turn: 4);
        table.AddMana(alice, "{G}{G}{U}");
        var visionWay = Assert.Single(Offered(table, alice), c => c.Card == vision);
        var bearsWay = Assert.Single(Offered(table, alice), c => c.Card == bears);

        var context = table.Context(alice);
        using (table.Game.EnterScope())
        {
            var offer = new OfferDryRun(context, table.Services.Effects);
            Assert.Null(offer.WhyNotCast(bears, bearsWay.Cost, null));
            Assert.Contains("CR 118.6", offer.WhyNotCast(vision, visionWay.Cost, null));
        }

        Assert.False(await table.ActAsync(alice, new PriorityAction.CastSpell(vision, [], AlternativeCost: visionWay.Cost)));
        Assert.Equal(ZoneType.Exile, vision.Zone);
        Assert.True(await table.ActAsync(alice, new PriorityAction.CastSpell(bears, [], AlternativeCost: bearsWay.Cost)));
        Assert.Equal(ZoneType.Stack, bears.Zone);
    }

    /// <summary>CR 118.6a, 608.2g: "without paying its mana cost" casts it.</summary>
    [Fact]
    public async Task TheMadWizardsLairCastsACardWithNoManaCostForFree()
    {
        using var table = Table();
        var (alice, bob) = (table.Alice, table.Bob);
        await ToDeepMinesAsync(table, alice);
        var vision = Stack(table, alice, ["Ancestral Vision", "Forest", "Island"])[0];
        table.Script(alice).QueueFromRevealed(vision);
        table.Script(alice).QueueTargets([bob]);
        var held = bob.Zones.Hand.GetCards().Count();

        await ToAsync(table, alice, "Mad Wizard's Lair");

        Assert.Equal(ZoneType.Graveyard, vision.Zone);
        Assert.Equal(held + 3, bob.Zones.Hand.GetCards().Count());
    }

    // ── Tomb of Annihilation ────────────────────────────────────────────

    [Fact]
    public async Task TombThroughTheVeilsOfFearAndTheSandfallCell()
    {
        using var table = Table();
        var (alice, bob, carol) = (table.Alice, table.Bob, table.Carol);
        var aliceLand = table.Place(alice, "Forest");
        var bears = table.Place(bob, "Grizzly Bears");
        var completed = table.Record<DungeonCompletedEvent>();
        var held = table.Place(alice, "Hill Giant", ZoneType.Hand);
        var bobs = table.Place(bob, "Elvish Mystic", ZoneType.Hand);

        // Trapped Entry: each player loses 1.
        await EnterAsync(table, alice, DungeonCatalog.Tomb);
        Assert.Equal((19, 19, 19), (alice.LifeTotal, bob.LifeTotal, carol.LifeTotal));

        // Veils of Fear: each in turn order; Alice discards, Bob declines, Carol has no card.
        var order = new List<Player>();
        table.Script(alice).QueueFromHand(hand => { order.Add(alice); Assert.Equal(ZoneType.Hand, bobs.Zone); return held; });
        table.Script(bob).QueueFromHand(hand => { order.Add(bob); Assert.Equal(ZoneType.Hand, held.Zone); return null; });
        await ToAsync(table, alice, "Veils of Fear");
        Assert.Equal([alice, bob], order);
        Assert.Equal((ZoneType.Graveyard, ZoneType.Hand), (held.Zone, bobs.Zone));
        Assert.Equal((19, 17, 17), (alice.LifeTotal, bob.LifeTotal, carol.LifeTotal));

        // Sandfall Cell: Alice declines, Bob sacrifices, Carol has nothing.
        table.Script(alice).QueueChoice(_ => []);
        table.Script(bob).QueueChoice(options => [Assert.Single(options)]);
        await ToAsync(table, alice, "Sandfall Cell");
        Assert.Equal((ZoneType.Battlefield, ZoneType.Graveyard), (aliceLand.Zone, bears.Zone));
        Assert.Equal((17, 17, 15), (alice.LifeTotal, bob.LifeTotal, carol.LifeTotal));

        // Cradle of the Death God: The Atropal.
        await ToAsync(table, alice, "Cradle of the Death God");
        var atropal = Assert.Single(alice.Zones.Battlefield.GetCards().OfType<Creature>());
        Assert.Equal(("The Atropal", 4, 4, true), (atropal.Name, atropal.Power, atropal.Toughness, atropal.IsToken));
        Assert.True(atropal.HasSupertype(CardSupertype.Legendary));
        Assert.True(atropal.HasSubtype(CardSubtype.God));
        Assert.True(atropal.HasSubtype(CardSubtype.Horror));
        Assert.True(atropal.HasEffectiveKeyword("Deathtouch"));
        Assert.Equal([ManaColor.Black], CardColors.GetColors(atropal));
        Assert.Single(completed);
        Assert.Equal(["Tomb of Annihilation"], alice.Venture.Completed);
    }

    [Fact]
    public async Task TheSandfallCellTakesACreatureAnArtifactOrALand()
    {
        using var table = Table();
        var (alice, bob, carol) = (table.Alice, table.Bob, table.Carol);
        await EnterAsync(table, alice, DungeonCatalog.Tomb);
        await ToAsync(table, alice, "Veils of Fear");
        var land = table.Place(alice, "Forest");
        var artifact = table.Place(bob, new Artifact("Relic", "1"));
        var creature = Creature(table, carol, "Carol's");
        var enchantment = table.Place(carol, new Enchantment("Shrine", "1"));
        var offered = new List<IReadOnlyList<object>>();
        table.Script(alice).QueueChoice(options => { offered.Add(options); return [land]; });
        table.Script(bob).QueueChoice(options => { offered.Add(options); return [artifact]; });
        table.Script(carol).QueueChoice(options => { offered.Add(options); return [creature]; });
        var together = table.Record<CardsMovedTogetherEvent>();
        var life = (alice.LifeTotal, bob.LifeTotal, carol.LifeTotal);

        await ToAsync(table, alice, "Sandfall Cell");

        Assert.Equal([1, 1, 1], offered.Select(o => o.Count));
        Assert.DoesNotContain(enchantment, offered[2]);
        Assert.All(new ICard[] { land, artifact, creature }, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        // CR 101.4 — the three leave together.
        Assert.Equal(3, Assert.Single(together).Moves.Moves.Count);
        Assert.Equal(life, (alice.LifeTotal, bob.LifeTotal, carol.LifeTotal));
    }

    [Fact]
    public async Task TheOublietteTakesACardACreatureAnArtifactAndALand()
    {
        using var table = Table();
        var alice = table.Alice;
        var held = table.Place(alice, "Hill Giant", ZoneType.Hand);
        var golem = table.Place(alice, "Ornithopter");
        var bears = table.Place(alice, "Grizzly Bears");
        var land = table.Place(alice, "Forest");
        var other = table.Place(alice, "Mountain");
        var bobs = Creature(table, table.Bob, "Theirs");
        await EnterAsync(table, alice, DungeonCatalog.Tomb);

        // The golem is the only artifact, so it is not offered as the creature (CR 609.3).
        var offered = new List<IReadOnlyList<object>>();
        table.Script(alice).QueueChoice(options => { offered.Add(options); return [options[0]]; });
        table.Script(alice).QueueChoice(options => { offered.Add(options); return [options[0]]; });
        table.Script(alice).QueueChoice(options => { offered.Add(options); return [land]; });
        await ToAsync(table, alice, "Oubliette");

        Assert.Equal(new object[] { bears }, offered[0]);
        Assert.Equal(new object[] { golem }, offered[1]);
        Assert.Equal(2, offered[2].Count);
        Assert.All(new ICard[] { held, golem, bears, land }, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
        Assert.Equal((ZoneType.Battlefield, ZoneType.Battlefield), (other.Zone, bobs.Zone));

        await ToAsync(table, alice, "Cradle of the Death God");
        Assert.Equal(["Tomb of Annihilation"], alice.Venture.Completed);
    }

    /// <summary>CR 609.3: as much as can be done, with one permanent that is two of the kinds.</summary>
    [Fact]
    public async Task TheOublietteSacrificesWhatItCan()
    {
        using var table = Table();
        var alice = table.Alice;
        var golem = table.Place(alice, "Ornithopter");
        await EnterAsync(table, alice, DungeonCatalog.Tomb);

        table.Script(alice).QueueChoice(options => [Assert.Single(options)]);
        await ToAsync(table, alice, "Oubliette");

        Assert.Equal(ZoneType.Graveyard, golem.Zone);
        Assert.Equal("Oubliette", Room(alice));
    }

    // ── Copies of a game ────────────────────────────────────────────────

    [Fact]
    public async Task ACopyResolvesTheOublietteOnItsOwnObjects()
    {
        using var table = Table();
        var alice = table.Alice;
        var bears = table.Place(alice, "Grizzly Bears");
        await EnterAsync(table, alice, DungeonCatalog.Tomb);
        SandboxGame? fork = null;
        AtPriority(table, alice, context => TopIs(context, "Oubliette"), () => fork = Fork(table, table.Services.Stack));
        table.Script(alice).QueueChoice(options => [options[0]]);

        await ToAsync(table, alice, "Oubliette");

        Assert.NotNull(fork);
        var copy = fork.State.PlayerFor(alice);
        var copied = copy.Zones.Battlefield.GetCards().Single(c => c.InstanceId == bears.InstanceId);
        await ResolveAsync(fork, copy);
        Assert.NotSame(bears, copied);
        Assert.Equal(ZoneType.Graveyard, copied.Zone);
        Assert.Equal("Oubliette", Room(copy));
    }

    [Fact]
    public async Task ACopyKeepsTheCreatureThatCannotAttackAndTheExiledCardsPermission()
    {
        using var table = Table();
        var (alice, bob) = (table.Alice, table.Bob);
        var theirs = Creature(table, bob, "Theirs");
        await EnterAsync(table, alice, DungeonCatalog.MadMage);
        await ScryToAsync(table, alice, "Dungeon Level", 1);
        table.Script(alice).QueueTargets([theirs]);
        await ToAsync(table, alice, "Twisted Caverns");
        await ScryToAsync(table, alice, "Lost Level", 2);
        var bears = Stack(table, alice, ["Grizzly Bears", "Hill Giant"])[0];
        await ToAsync(table, alice, "Runestone Caverns");

        var fork = Fork(table);

        var copy = fork.State.PlayerFor(alice);
        var copiedBob = fork.State.PlayerFor(bob);
        var copied = copiedBob.Zones.Battlefield.GetCards().OfType<Creature>().Single();
        Assert.NotSame(theirs, copied);
        Assert.True(HeldFromAttacking(copied));
        Assert.NotSame(theirs.ActiveEffects, copied.ActiveEffects);

        var exiled = copy.Zones.Exile.GetCards().Single(c => c.InstanceId == bears.InstanceId);
        Assert.NotSame(bears, exiled);
        Assert.Same(copy, ((Card)exiled).RuntimeExileCastAllowedCaster);
        Assert.Equal("Runestone Caverns", Room(copy));
        Assert.Equal("Runestone Caverns", Room(alice));
    }

    [Fact]
    public async Task ACopyCastsFromTheMadWizardsLairInTheCopyOnly()
    {
        using var table = Table();
        var alice = table.Alice;
        await ToDeepMinesAsync(table, alice);
        var giant = Stack(table, alice, ["Hill Giant", "Forest", "Island"])[0];
        SandboxGame? fork = null;
        AtPriority(table, alice, context => TopIs(context, "Mad Wizard's Lair"),
            () => fork = Fork(table, table.Services.Stack));
        table.Script(alice).QueueFromRevealed((ICard?)null);

        await ToAsync(table, alice, "Mad Wizard's Lair");

        Assert.NotNull(fork);
        var copy = fork.State.PlayerFor(alice);
        await ResolveAsync(fork, copy);
        var cast = copy.Zones.Battlefield.GetCards().Single(c => c.Name == "Hill Giant");
        Assert.NotSame(giant, cast);
        Assert.Equal(ZoneType.Hand, giant.Zone);
        Assert.Equal(["Dungeon of the Mad Mage"], copy.Venture.Completed);
    }

    // ── The printed cards ───────────────────────────────────────────────

    /// <summary>The cards' rooms, arrows and targeting rooms (tafr 20 to 22).</summary>
    [Theory]
    [InlineData("Lost Mine of Phandelver", new[]
    {
        "Cave Entrance > Goblin Lair, Mine Tunnels",
        "Goblin Lair > Storeroom, Dark Pool",
        "Mine Tunnels > Dark Pool, Fungi Cavern",
        "Storeroom > Temple of Dumathoin",
        "Dark Pool > Temple of Dumathoin",
        "Fungi Cavern > Temple of Dumathoin",
        "Temple of Dumathoin > ",
    }, new[] { "Storeroom", "Fungi Cavern" })]
    [InlineData("Dungeon of the Mad Mage", new[]
    {
        "Yawning Portal > Dungeon Level",
        "Dungeon Level > Goblin Bazaar, Twisted Caverns",
        "Goblin Bazaar > Lost Level",
        "Twisted Caverns > Lost Level",
        "Lost Level > Runestone Caverns, Muiral's Graveyard",
        "Runestone Caverns > Deep Mines",
        "Muiral's Graveyard > Deep Mines",
        "Deep Mines > Mad Wizard's Lair",
        "Mad Wizard's Lair > ",
    }, new[] { "Twisted Caverns" })]
    [InlineData("Tomb of Annihilation", new[]
    {
        "Trapped Entry > Veils of Fear, Oubliette",
        "Veils of Fear > Sandfall Cell",
        "Oubliette > Cradle of the Death God",
        "Sandfall Cell > Cradle of the Death God",
        "Cradle of the Death God > ",
    }, new string[0])]
    public void TheDungeonsHaveTheirPrintedRoomsAndArrows(string name, string[] rooms, string[] targeting)
    {
        var dungeon = Assert.Single(DungeonCatalog.All, d => d.Name == name);

        Assert.False(dungeon.IsUndercity);
        Assert.Equal(rooms,
            dungeon.Rooms.Select(r => $"{r.Name} > {string.Join(", ", r.LeadsTo.Select(i => dungeon.Rooms[i].Name))}"));
        Assert.Equal(targeting, dungeon.Rooms.Where(r => r.Targets.Count > 0).Select(r => r.Name));
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    private static TestGame Table()
    {
        var table = new TestGame(alice: new(Deck: Deck), bob: new(Deck: Deck), carol: new(Deck: Deck));
        table.SetTurn(table.Alice);
        return table;
    }

    /// <summary>Venture into <paramref name="dungeon"/> from outside one.</summary>
    private static Task EnterAsync(TestGame table, Player player, DungeonDefinition dungeon)
    {
        table.Script(player).QueueMode(DungeonCatalog.All.TakeWhile(d => d != dungeon).Count());
        return VentureAsync(table, player);
    }

    /// <summary>Venture into the room <paramref name="room"/>, one arrow down.</summary>
    private static async Task ToAsync(TestGame table, Player player, string room)
    {
        var dungeon = player.Venture.Current!;
        var exits = dungeon.Definition.Rooms[dungeon.Room].LeadsTo;
        var index = exits.ToList().FindIndex(i => dungeon.Definition.Rooms[i].Name == room);
        Assert.True(index >= 0, $"{room} is not one arrow down.");
        if (exits.Count > 1) table.Script(player).QueueMode(index);
        await VentureAsync(table, player);
        Assert.Equal(room, dungeon.Definition.Rooms[dungeon.Room].Name);
    }

    /// <summary><see cref="ToAsync"/> into a scry room, leaving the cards where they are.</summary>
    private static Task ScryToAsync(TestGame table, Player player, string room, int count)
    {
        table.Script(player).QueueScryDecision(
            new ScryAction.ScryDecision([], player.Zones.Library.GetCards().Take(count).ToList()));
        return ToAsync(table, player, room);
    }

    private static async Task ToDeepMinesAsync(TestGame table, Player player)
    {
        await EnterAsync(table, player, DungeonCatalog.MadMage);
        await ScryToAsync(table, player, "Dungeon Level", 1);
        await ToAsync(table, player, "Goblin Bazaar");
        await ScryToAsync(table, player, "Lost Level", 2);
        await ToAsync(table, player, "Muiral's Graveyard");
        await ScryToAsync(table, player, "Deep Mines", 3);
    }

    private static void KeepOnTop(TestGame table, Player player) =>
        table.Script(player).QueueScryDecision(new ScryAction.ScryDecision([], [Top(player)]));

    private static Creature Creature(TestGame table, Player player, string name) =>
        table.Place(player, new Creature(name, "1", 2, 2));

    private static bool HeldFromAttacking(Permanent creature) =>
        creature.ActiveEffects!.HasRestriction(creature, Majik.Core.Effects.CombatRestriction.CannotAttack);

    private static ICard Top(Player player) => player.Zones.Library.GetCards().First();

    private static List<PermittedCast> Offered(TestGame table, Player player) =>
        [.. PlayPermissions.Casts(player, table.Players, table.Alice, turnNumber: 4).Where(c => c.Zone == ZoneType.Exile)];

    /// <summary>Put these cards on top of the player's library, the first on top.</summary>
    private static Card[] Stack(TestGame table, Player player, string[] names)
    {
        var cards = names.Select(name => table.Place(player, name, ZoneType.Library)).ToArray();
        var library = player.Zones.Library;
        foreach (var card in cards.Reverse())
        {
            library.RemoveCard(card);
            library.InsertCardAt(0, card);
        }

        return cards;
    }

    private static string? Room(Player player) =>
        player.Venture.Current is { } dungeon ? dungeon.Definition.Rooms[dungeon.Room].Name : null;

    private static SandboxGame Fork(TestGame table, Majik.Core.Stack.Stack? stack = null) =>
        SandboxGame.From(table.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: stack);

    private static async Task ResolveAsync(SandboxGame fork, Player active)
    {
        using (fork.Driver.Open())
        {
            fork.Driver.SetPosition(active, 1, StepStateType.PreCombatMain);
            await fork.Driver.PriorityRoundAsync();
        }
    }
}
