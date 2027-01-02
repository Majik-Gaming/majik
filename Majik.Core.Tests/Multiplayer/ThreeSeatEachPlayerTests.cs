using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// #4814 — every "each player" line of a playable implemented card, at a
/// table of three: Alice, Bob and Carol are each affected (CR 101.4 where they
/// choose), and "each player's upkeep" comes round for every seat. Carol, the
/// third seat, is the one a "you and the opponent" shortcut misses. Each proof
/// plays the card built by name in a real game and is claimed in
/// <c>three-seat-proofs.tsv</c>.
/// </summary>
public class ThreeSeatEachPlayerTests
{
    private const OpponentWordings Each = OpponentWordings.EachPlayer;

    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;
    private Player[] Everyone => [Alice, Bob, Carol];

    private void GiveLibrary(Player player, int cards, string name = "Island")
    {
        for (var i = 0; i < cards; i++) _game.Place(player, name, ZoneType.Library);
    }

    private Dictionary<Player, Card> GiveEach(string name, ZoneType zone = ZoneType.Battlefield) =>
        Everyone.ToDictionary(p => p, p => _game.Place(p, name, zone));

    private void EveryoneIsAt(int life)
    {
        foreach (var player in Everyone) player.LifeTotal.Should().Be(life, $"{player.Name} is a player too");
    }

    [Fact]
    [ThreeSeatProof("Cloudthresher", 3, Each)]
    public async Task Cloudthresher_WhenItEnters_DamagesEveryFlyerAndEveryPlayer()
    {
        var flyers = GiveEach("Serra Angel");
        var walkers = GiveEach("Grizzly Bears");

        _game.Enter(Alice, "Cloudthresher");
        await _game.ResolveAsync();

        EveryoneIsAt(18);
        foreach (var angel in flyers.Values.Cast<Permanent>()) angel.MarkedDamage.Should().Be(2, angel.Controller!.Name);
        foreach (var bears in walkers.Values.Cast<Permanent>()) bears.MarkedDamage.Should().Be(0, bears.Controller!.Name);
    }

    // CR 101.4: where the players choose, it is Carol's turn, so APNAP order
    // (Carol, Alice, Bob) differs from seat order.
    private static readonly string[] FromCarol = ["Carol", "Alice", "Bob"];

    private readonly List<string> _asked = [];

    /// <summary>Each player gets another card and chooses it.</summary>
    private Dictionary<Player, Card> EachChoosesFromHand() => Everyone.ToDictionary(p => p, p =>
    {
        var chosen = _game.Place(p, "Mountain", ZoneType.Hand);
        _game.Script(p).QueueFromHand(_ => { _asked.Add(p.Name); return chosen; });
        return chosen;
    });

    private void QueueSacrifice(Player player, Card chosen) => _game.Script(player).QueueChoice(options =>
    {
        _asked.Add(player.Name);
        return options.Where(o => ReferenceEquals(o, chosen)).ToList();
    });

    private async Task CastAsync(string spell, string mana, params object[] targets)
    {
        var card = _game.Place(Alice, spell, ZoneType.Hand);
        _game.AddMana(Alice, mana);
        (await _game.CastAsync(Alice, card, targets)).Should().BeTrue($"{spell} is cast");
        await _game.ResolveAsync();
    }

    private static IActivatedAbility Activated(Card card) =>
        card.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility);

    private async Task UpkeepOfAsync(Player player, int turn)
    {
        _game.SetTurn(player, StepStateType.Untap, turn);
        await _game.BeginStepAsync(StepStateType.Upkeep);
    }

    // CR 121.2c: each seat draws by the damage that its own sources dealt, Carol's included.
    [Fact]
    [ThreeSeatProof("Grothama, All-Devouring", 2, Each)]
    public async Task Grothama_EachPlayerDrawsByTheirOwnDamage()
    {
        foreach (var player in Everyone) GiveLibrary(player, 6);
        var grothama = (Permanent)_game.Place(Alice, "Grothama, All-Devouring");
        var bears = GiveEach("Grizzly Bears");
        using (_game.Game.EnterScope())
            for (var seat = 0; seat < Everyone.Length; seat++)
                DamageFunnel.Deal(grothama, seat + 1, (Permanent)bears[Everyone[seat]]);

        _game.Leave(grothama, ZoneType.Exile);
        await _game.ResolveAsync();

        Everyone.Select(player => player.Zones.Hand.GetCards().Count()).Should().Equal(1, 2, 3);
    }

    // ── Spells ──────────────────────────────────────────────────────────

    [Theory]
    [ThreeSeatCase("Flame Rift", 1, Each, "1R", 4)]
    public async Task ASpell_DamagesEachPlayer(string spell, string mana, int damage)
    {
        await CastAsync(spell, mana);

        EveryoneIsAt(20 - damage);
    }

    [Fact]
    [ThreeSeatProof("Raphael's Technique", 2, Each)]
    public async Task EachPlayerCanChooseToRedrawTheirHand()
    {
        foreach (var player in Everyone) GiveLibrary(player, 7);
        var original = GiveEach("Forest", ZoneType.Hand);
        _game.Script(Alice).QueueYesNo(true);
        _game.Script(Bob).QueueYesNo(false);
        _game.Script(Carol).QueueYesNo(true);

        await CastAsync("Raphael's Technique", "4RR");

        foreach (var player in new[] { Alice, Carol })
        {
            original[player].Zone.Should().Be(ZoneType.Graveyard);
            player.Zones.Hand.Count.Should().Be(7);
        }
        Bob.Zones.Hand.CardsView.Should().Equal(original[Bob]);
        Bob.Zones.Library.Count.Should().Be(7);
    }

    // CR 608.2c: the permanent goes back first, then every seat mills.
    [Fact]
    [ThreeSeatProof("Winds of Rebuke", 1, Each)]
    public async Task WindsOfRebuke_EachPlayerMillsTwo()
    {
        foreach (var player in Everyone) GiveLibrary(player, 3);
        var carols = _game.Place(Carol, "Grizzly Bears");

        await CastAsync("Winds of Rebuke", "1U", carols);

        carols.Zone.Should().Be(ZoneType.Hand);
        Everyone.Select(player => player.Zones.Graveyard.GetCards().Count(card => card.Name == "Island")).Should().Equal(2, 2, 2);
    }

    [Fact]
    [ThreeSeatProof("Unseal the Necropolis", 1, Each)]
    public async Task UnsealTheNecropolisMillsAllThreeSeatsBeforeOnlyItsControllerReturnsCards()
    {
        foreach (var player in Everyone) GiveLibrary(player, 4, "Grizzly Bears");
        var returned = Alice.Zones.Library.CardsView.Take(2).ToArray();
        _game.Script(Alice).QueueChoice(options =>
        {
            Assert.All(Everyone, player => Assert.Equal(1, player.Zones.Library.Count));
            Assert.All(returned, card => Assert.Contains(card, options));
            Assert.All(options, item => Assert.Same(Alice, Assert.IsAssignableFrom<ICard>(item).Owner));
            return returned;
        });

        await CastAsync("Unseal the Necropolis", "2B");

        Assert.Equal(returned, Alice.Zones.Hand.CardsView);
        Assert.Empty(Bob.Zones.Hand.CardsView);
        Assert.Empty(Carol.Zones.Hand.CardsView);
    }

    [Fact]
    [ThreeSeatProof("Slagstorm", 1, Each, 2)]
    public async Task Slagstorm_SecondMode_DamagesEachPlayer()
    {
        _game.Script(Alice).QueueMode(1);

        await CastAsync("Slagstorm", "1RR");

        EveryoneIsAt(17);
    }

    // CR 121.2c — every seat draws all of its cards, Carol's included.
    [Fact]
    [ThreeSeatProof("Vision Skeins", 1, Each)]
    public async Task VisionSkeins_EachPlayerDraws()
    {
        foreach (var player in Everyone) GiveLibrary(player, 3);

        await CastAsync("Vision Skeins", "1U");

        foreach (var player in Everyone) player.Zones.Hand.GetCards().Should().HaveCount(2, $"{player.Name} is a player too");
    }

    [Fact]
    [ThreeSeatProof("Earthquake", 1, Each)]
    public async Task Earthquake_DamagesEachPlayerAndEachCreatureWithoutFlying()
    {
        var bears = GiveEach("Grizzly Bears");
        _game.Script(Alice).QueueX(2);

        await CastAsync("Earthquake", "2R");

        EveryoneIsAt(18);
        foreach (var bear in bears.Values) bear.Zone.Should().Be(ZoneType.Graveyard);
    }

    // #6518 — "deals N damage to each [creature] and each player". The X of an X card is 2.
    [Theory]
    [ThreeSeatCase("Cave-In", 2, Each, 2, "Hill Giant")]
    [ThreeSeatCase("Claws of Wirewood", 1, Each, 3, "Serra Angel")]
    [ThreeSeatCase("Dakmor Plague", 1, Each, 3, "Hill Giant")]
    [ThreeSeatCase("Delete", 1, Each, 2, "Hill Giant")]
    [ThreeSeatCase("Dry Spell", 1, Each, 1, "Hill Giant")]
    [ThreeSeatCase("Famine", 1, Each, 3, "Hill Giant")]
    [ThreeSeatCase("Fault Line", 1, Each, 2, "Hill Giant")]
    [ThreeSeatCase("Fire Tempest", 1, Each, 6, "Hill Giant")]
    [ThreeSeatCase("Hurricane", 1, Each, 2, "Serra Angel")]
    [ThreeSeatCase("Inferno", 1, Each, 6, "Hill Giant")]
    [ThreeSeatCase("Psychotic Haze", 1, Each, 1, "Hill Giant")]
    [ThreeSeatCase("Rain of Embers", 1, Each, 1, "Hill Giant")]
    [ThreeSeatCase("Squall Line", 1, Each, 2, "Serra Angel")]
    [ThreeSeatCase("Steam Blast", 1, Each, 2, "Hill Giant")]
    // One Beast a seat, so X is 3.
    [ThreeSeatCase("Volcanic Fallout", 2, Each, 2, "Hill Giant")]
    [ThreeSeatCase("Thunder of Hooves", 1, Each, 3, "Leatherback Baloth")]
    public async Task DamageToEachCreatureAndEachPlayer_ReachesAllThree(string spell, int amount, string named)
    {
        var creatures = GiveEach(named);
        var cost = EmbeddedCardRepository.Shared.GetByName(spell)!.ManaCost!;
        if (cost.Contains("{X}", StringComparison.Ordinal)) _game.Script(Alice).QueueX(2);

        await CastAsync(spell, cost.Replace("{X}", "{2}", StringComparison.Ordinal)
            .Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal));

        EveryoneIsAt(20 - amount);
        foreach (var creature in creatures.Values.Cast<Permanent>())
        {
            if (creature.Zone == ZoneType.Battlefield) creature.MarkedDamage.Should().Be(amount, creature.Controller!.Name);
            else creature.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Ifh-Bíff Efreet", 2, Each, "G", true, true)]
    [ThreeSeatCase("Squallmonger", 1, Each, "2", true, false)]
    [ThreeSeatCase("Warmonger", 1, Each, "2", false, false)]
    [ThreeSeatCase("Warmonger", 1, Each, "2", false, true)]
    public async Task SharedDamageReachesEverySeatAndKeepsItsSource(string name, string mana, bool hitsFlying, bool sourceLeaves)
    {
        using var scope = _game.Game.EnterScope();
        var source = (Permanent)_game.Place(Alice, name);
        var flying = (Permanent)_game.Place(Bob, "Serra Angel");
        var ground = (Permanent)_game.Place(Carol, "Grizzly Bears");
        _game.AddMana(Carol, mana);
        _game.SetTurn(Carol);

        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        Assert.True(await _game.ActivateAsync(Carol, ability));
        Assert.Same(Carol, Assert.Single(_game.Services.Stack.GetAll()).Controller);
        var damage = _game.Record<DamageDealtEvent>();
        source.ChangeController(Bob);
        if (sourceLeaves) _game.Leave(source, ZoneType.Graveyard);
        await _game.ResolveAsync();

        EveryoneIsAt(19);
        Assert.Equal(hitsFlying ? (1, 0) : (0, 1), (flying.MarkedDamage, ground.MarkedDamage));
        var hit = Assert.Single(damage, hit => hit.TargetPlayer == Carol);
        // CR 113.7a, 608.2h: the permanent deals the damage, even when it leaves.
        Assert.Same(source, hit.SourceCard);
        Assert.Same(Bob, hit.DealingController);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Borrowing the East Wind", 1, Each, "1GG", true)]
    [ThreeSeatCase("Rolling Earthquake", 1, Each, "1R", false)]
    public async Task HorsemanshipDamageReachesEverySeatAndThePrintedCreatures(string spell, string mana, bool hitsRiders)
    {
        var riders = GiveEach("Shu Cavalry");
        var walkers = GiveEach("Grizzly Bears");
        _game.Script(Alice).QueueX(1);

        await CastAsync(spell, mana);

        EveryoneIsAt(19);
        foreach (var player in Everyone)
        {
            ((Permanent)riders[player]).MarkedDamage.Should().Be(hitsRiders ? 1 : 0);
            ((Permanent)walkers[player]).MarkedDamage.Should().Be(hitsRiders ? 0 : 1);
        }
    }

    [Fact]
    [ThreeSeatProof("All Is Dust", 1, Each)]
    public async Task AllIsDust_EachPlayerSacrificesTheirColoredPermanents()
    {
        var colored = GiveEach("Grizzly Bears");
        var colorless = GiveEach("Memnite");

        await CastAsync("All Is Dust", "7");

        foreach (var card in colored.Values) card.Zone.Should().Be(ZoneType.Graveyard);
        foreach (var card in colorless.Values) card.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ThreeSeatProof("Smallpox", 1, Each)]
    public async Task Smallpox_EachPlayerLosesOneDiscardsAndSacrificesACreatureAndALand()
    {
        var kept = GiveEach("Island", ZoneType.Hand).Values
            .Concat(GiveEach("Grizzly Bears").Values).Concat(GiveEach("Forest").Values).ToList();
        var discarded = EachChoosesFromHand();
        var creatures = GiveEach("Runeclaw Bear");
        var lands = GiveEach("Plains");
        foreach (var player in Everyone) QueueSacrifice(player, creatures[player]);
        foreach (var player in Everyone) QueueSacrifice(player, lands[player]);
        _game.SetTurn(Carol);
        var smallpox = _game.Place(Carol, "Smallpox", ZoneType.Hand);
        _game.AddMana(Carol, "BB");

        (await _game.CastAsync(Carol, smallpox)).Should().BeTrue();
        await _game.ResolveAsync();

        EveryoneIsAt(19);
        // One instruction after the other (CR 608.2c), each chosen in APNAP order.
        _asked.Should().Equal([.. FromCarol, .. FromCarol, .. FromCarol]);
        foreach (var card in discarded.Values.Concat(creatures.Values).Concat(lands.Values))
            card.Zone.Should().Be(ZoneType.Graveyard, $"{card.Owner!.Name} is a player too");
        foreach (var card in kept) card.Zone.Should().NotBe(ZoneType.Graveyard, "one of each, of their choice");
    }

    [Fact]
    [ThreeSeatProof("Living End", 2, Each)]
    public async Task LivingEnd_EachPlayerSwapsTheirCreaturesWithTheirGraveyard()
    {
        var buried = GiveEach("Colossal Dreadmaw", ZoneType.Graveyard);
        var living = GiveEach("Grizzly Bears");
        // Living End has no mana cost: Violent Outburst's cascade casts it (CR 702.85a).
        _game.Place(Alice, "Living End", ZoneType.Library);
        _game.Script(Alice).QueueYesNo(true);

        await CastAsync("Violent Outburst", "1RG");

        foreach (var card in buried.Values) card.Zone.Should().Be(ZoneType.Battlefield, $"{card.Owner!.Name} is a player too");
        foreach (var card in living.Values) card.Zone.Should().Be(ZoneType.Graveyard, $"{card.Owner!.Name} is a player too");
    }

    // ── When this enters ────────────────────────────────────────────────

    [Fact]
    [ThreeSeatProof("Fanatic of the Harrowing", 1, Each)]
    public async Task FanaticOfTheHarrowing_EachPlayerDiscards_AndYouDraw()
    {
        GiveLibrary(Alice, 1);
        var kept = GiveEach("Forest", ZoneType.Hand);
        var discarded = EachChoosesFromHand();
        _game.SetTurn(Carol);
        _game.Enter(Alice, "Fanatic of the Harrowing");

        await _game.ResolveAsync();

        _asked.Should().Equal(FromCarol);
        foreach (var card in discarded.Values) card.Zone.Should().Be(ZoneType.Graveyard, $"{card.Owner!.Name} is a player too");
        foreach (var card in kept.Values) card.Zone.Should().Be(ZoneType.Hand);
        Alice.Zones.Hand.Count.Should().Be(2, "Alice discarded, so she draws");
        Bob.Zones.Hand.Count.Should().Be(1);
        Carol.Zones.Hand.Count.Should().Be(1);
    }

    [Fact]
    [ThreeSeatProof("Plaguecrafter", 1, Each)]
    public async Task Plaguecrafter_EachPlayerSacrifices_AndAPlayerWhoCannotDiscards()
    {
        // Alice and Bob have creatures; Carol has none and discards.
        var alices = _game.Place(Alice, "Grizzly Bears");
        var bobs = _game.Place(Bob, "Grizzly Bears");
        var bobsSecond = _game.Place(Bob, "Runeclaw Bear");
        var bobsCard = _game.Place(Bob, "Island", ZoneType.Hand);
        var carolsCard = _game.Place(Carol, "Island", ZoneType.Hand);
        var carolsSecond = _game.Place(Carol, "Mountain", ZoneType.Hand);
        _game.Script(Alice).QueueFromBattlefield(_ => { _asked.Add("Alice"); return alices; });
        _game.Script(Bob).QueueFromBattlefield(_ => { _asked.Add("Bob"); return bobsSecond; });
        _game.Script(Carol).QueueFromHand(_ => { _asked.Add("Carol"); return carolsSecond; });
        _game.SetTurn(Carol);
        var crafter = _game.Enter(Alice, "Plaguecrafter");

        await _game.ResolveAsync();

        _asked.Should().Equal(FromCarol);
        alices.Zone.Should().Be(ZoneType.Graveyard);
        crafter.Zone.Should().Be(ZoneType.Battlefield, "Alice chose the other creature");
        bobsSecond.Zone.Should().Be(ZoneType.Graveyard);
        bobs.Zone.Should().Be(ZoneType.Battlefield);
        bobsCard.Zone.Should().Be(ZoneType.Hand, "Bob sacrificed");
        carolsSecond.Zone.Should().Be(ZoneType.Graveyard, "Carol could not sacrifice");
        carolsCard.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    [ThreeSeatProof("Sunspine Lynx", 3, Each)]
    public async Task SunspineLynx_DamagesEachPlayerForTheirNonbasicLands()
    {
        _game.Place(Bob, "Stomping Ground");
        _game.Place(Carol, "Stomping Ground");
        _game.Place(Carol, "Steam Vents");
        _game.Place(Alice, "Forest");
        _game.Enter(Alice, "Sunspine Lynx");

        await _game.ResolveAsync();

        Alice.LifeTotal.Should().Be(20, "a basic land does not count");
        Bob.LifeTotal.Should().Be(19);
        Carol.LifeTotal.Should().Be(18);
    }

    // ── Activated and loyalty abilities ─────────────────────────────────

    [Fact]
    [ThreeSeatProof("Geier Reach Sanitarium", 2, Each)]
    public async Task GeierReachSanitarium_EachPlayerDrawsThenDiscardsACardOfTheirChoice()
    {
        foreach (var player in Everyone) GiveLibrary(player, 1);
        var kept = GiveEach("Forest", ZoneType.Hand);
        var discarded = EachChoosesFromHand();
        var sanitarium = _game.Place(Alice, "Geier Reach Sanitarium");
        _game.SetTurn(Carol);
        _game.AddMana(Alice, "2");

        (await _game.ActivateAsync(Alice, Activated(sanitarium))).Should().BeTrue();
        await _game.ResolveAsync();

        _asked.Should().Equal(FromCarol);
        foreach (var player in Everyone)
        {
            player.Zones.Library.Count.Should().Be(0, $"{player.Name} drew");
            player.Zones.Hand.Count.Should().Be(2);
            discarded[player].Zone.Should().Be(ZoneType.Graveyard);
            kept[player].Zone.Should().Be(ZoneType.Hand);
        }
    }

    [Fact]
    [ThreeSeatProof("Mikokoro, Center of the Sea", 2, Each)]
    public async Task Mikokoro_EachPlayerDraws()
    {
        foreach (var player in Everyone) GiveLibrary(player, 1);
        var mikokoro = _game.Place(Alice, "Mikokoro, Center of the Sea");
        _game.AddMana(Alice, "2");

        (await _game.ActivateAsync(Alice, Activated(mikokoro))).Should().BeTrue();
        await _game.ResolveAsync();

        foreach (var player in Everyone) player.Zones.Hand.Count.Should().Be(1, $"{player.Name} is a player too");
    }

    [Fact]
    [ThreeSeatProof("Faerie Mastermind", 4, Each)]
    public async Task FaerieMastermind_EachPlayerDraws()
    {
        foreach (var player in Everyone) GiveLibrary(player, 1);
        var mastermind = _game.Place(Alice, "Faerie Mastermind");
        _game.AddMana(Alice, "3U");

        (await _game.ActivateAsync(Alice, Activated(mastermind))).Should().BeTrue();
        await _game.ResolveAsync();

        foreach (var player in Everyone) player.Zones.Hand.Count.Should().Be(1, $"{player.Name} is a player too");
    }

    [Fact]
    [ThreeSeatProof("Liliana of the Veil", 1, Each)]
    public async Task LilianaOfTheVeil_PlusOne_EachPlayerDiscards()
    {
        var kept = GiveEach("Island", ZoneType.Hand);
        var discarded = EachChoosesFromHand();
        _game.SetTurn(Carol);
        var liliana = _game.Place(Carol, "Liliana of the Veil");
        var plusOne = liliana.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == 1);

        await _game.ActAsync(Carol, new PriorityAction.ActivateLoyaltyAbility(plusOne, []));
        await _game.ResolveAsync();

        _asked.Should().Equal(FromCarol);
        foreach (var card in discarded.Values) card.Zone.Should().Be(ZoneType.Graveyard, $"{card.Owner!.Name} is a player too");
        foreach (var card in kept.Values) card.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    [ThreeSeatProof("Field of Ruin", 2, Each)]
    [ThreeSeatProof("Field of Ruin", 2, OpponentWordings.AnOpponent)]
    public async Task FieldOfRuin_DestroysTheThirdSeatsLand_AndEachPlayerFetchesABasic()
    {
        foreach (var player in Everyone)
        {
            GiveLibrary(player, 1, "Forest");
            _game.Script(player).QueueLibraryPick(basics => { _asked.Add(player.Name); return basics[0]; });
        }
        var carols = _game.Place(Carol, "Stomping Ground");
        var field = _game.Place(Alice, "Field of Ruin");
        _game.SetTurn(Carol);

        _game.AddMana(Alice, "1");
        (await _game.ActivateAsync(Alice, Activated(field), carols)).Should().BeFalse("the cost is {2}");
        _game.AddMana(Alice, "1");
        (await _game.ActivateAsync(Alice, Activated(field), carols)).Should().BeTrue();
        await _game.ResolveAsync();

        carols.Zone.Should().Be(ZoneType.Graveyard, "a land an opponent controls: Carol is one");
        _asked.Should().Equal(FromCarol);
        foreach (var player in Everyone)
            player.Zones.Battlefield.GetCards().Should().ContainSingle(c => c.Name == "Forest", $"{player.Name} searches too");
    }

    // ── At the beginning of each player's upkeep or draw step ───────────

    [Theory]
    [ThreeSeatCase("Roiling Vortex", 1, Each, 1)]
    [ThreeSeatCase("Sulfuric Vortex", 1, Each, 2)]
    public async Task AtEachPlayersUpkeep_ThatPlayerIsDealtDamage(string card, int damage)
    {
        _game.Place(Alice, card);

        await UpkeepOfAsync(Bob, 2);
        Bob.LifeTotal.Should().Be(20 - damage);
        Carol.LifeTotal.Should().Be(20, "it is Bob's upkeep");

        await UpkeepOfAsync(Carol, 3);
        Carol.LifeTotal.Should().Be(20 - damage, "Carol's upkeep is a player's upkeep too");

        await UpkeepOfAsync(Alice, 4);
        Alice.LifeTotal.Should().Be(20 - damage);
        Bob.LifeTotal.Should().Be(20 - damage, "once, at his own upkeep");
    }

    [Fact]
    [ThreeSeatProof("Gibbering Descent", 1, Each)]
    public async Task GibberingDescent_AtEachPlayersUpkeep_ThatPlayerLosesOneAndDiscards()
    {
        var held = GiveEach("Island", ZoneType.Hand);
        _game.Place(Alice, "Gibbering Descent");

        await UpkeepOfAsync(Bob, 2);
        held[Bob].Zone.Should().Be(ZoneType.Graveyard);
        Bob.LifeTotal.Should().Be(19);
        held[Carol].Zone.Should().Be(ZoneType.Hand, "it is Bob's upkeep");

        await UpkeepOfAsync(Carol, 3);
        held[Carol].Zone.Should().Be(ZoneType.Graveyard, "Carol's upkeep is a player's upkeep too");
        Carol.LifeTotal.Should().Be(19);
        held[Alice].Zone.Should().Be(ZoneType.Hand, "it has not been her upkeep");
        Alice.LifeTotal.Should().Be(20);

        await UpkeepOfAsync(Alice, 4);
        held[Alice].Zone.Should().Be(ZoneType.Graveyard);
        Alice.LifeTotal.Should().Be(19);
    }

    [Fact]
    [ThreeSeatProof("Necrogoyf", 2, Each)]
    public async Task Necrogoyf_AtEachPlayersUpkeep_ThatPlayerDiscards()
    {
        var held = GiveEach("Island", ZoneType.Hand);
        _game.Place(Alice, "Necrogoyf");

        await UpkeepOfAsync(Bob, 2);
        held[Bob].Zone.Should().Be(ZoneType.Graveyard);
        held[Carol].Zone.Should().Be(ZoneType.Hand, "it is Bob's upkeep");

        await UpkeepOfAsync(Carol, 3);
        held[Carol].Zone.Should().Be(ZoneType.Graveyard, "Carol's upkeep is a player's upkeep too");
        held[Alice].Zone.Should().Be(ZoneType.Hand, "it has not been her upkeep");

        await UpkeepOfAsync(Alice, 4);
        held[Alice].Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ThreeSeatProof("Asylum Visitor", 1, Each)]
    public async Task AsylumVisitor_AtEachPlayersUpkeep_IfThatPlayerHasNoHand_YouDrawAndLoseOne()
    {
        GiveLibrary(Alice, 3);
        _game.Place(Bob, "Island", ZoneType.Hand);
        _game.Place(Alice, "Asylum Visitor");

        await UpkeepOfAsync(Alice, 1);
        Alice.Zones.Hand.Count.Should().Be(1, "her own hand is empty at her upkeep");
        Alice.LifeTotal.Should().Be(19);

        await UpkeepOfAsync(Bob, 2);
        Alice.Zones.Hand.Count.Should().Be(1, "Bob has a card in hand");

        await UpkeepOfAsync(Carol, 3);
        Alice.Zones.Hand.Count.Should().Be(2, "Carol's hand is empty at her upkeep");
        Alice.LifeTotal.Should().Be(18);
        Carol.LifeTotal.Should().Be(20, "you lose the life, not that player");
    }

    [Fact]
    [ThreeSeatProof("Howling Mine", 1, Each)]
    public async Task HowlingMine_AtEachPlayersDrawStep_ThatPlayerDrawsAnAdditionalCard()
    {
        foreach (var player in Everyone) GiveLibrary(player, 4);
        _game.Place(Alice, "Howling Mine");

        await _game.RunTurnAsync(Bob, 2);
        Bob.Zones.Hand.Count.Should().Be(2, "his draw and the Mine's");
        Carol.Zones.Hand.Count.Should().Be(0, "it was Bob's draw step");

        await _game.RunTurnAsync(Carol, 3);
        Carol.Zones.Hand.Count.Should().Be(2, "Carol's draw step is a player's draw step too");
        Alice.Zones.Hand.Count.Should().Be(0);

        await _game.RunTurnAsync(Alice, 4);
        Alice.Zones.Hand.Count.Should().Be(2, "her own draw step too");
    }

    // ── Whenever this attacks ───────────────────────────────────────────

    [Fact]
    [ThreeSeatProof("Etali, Primal Storm", 1, Each)]
    public async Task Etali_WhenItAttacks_ExilesFromEveryLibraryAndCastsInTheChosenOrder()
    {
        var etali = (Creature)_game.Place(Alice, "Etali, Primal Storm");
        // Alice draws for her turn before she attacks: her Forest is second from the top.
        var drawn = _game.Place(Alice, "Swamp", ZoneType.Library);
        var land = _game.Place(Alice, "Forest", ZoneType.Library);
        var bear = _game.Place(Bob, "Grizzly Bears", ZoneType.Library);
        var giant = _game.Place(Carol, "Hill Giant", ZoneType.Library);
        foreach (var player in Everyone) GiveLibrary(player, 2);
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(etali, Bob)]));
        _game.Script(Alice).QueueChoice(cards => [cards.Single(card => ReferenceEquals(card, giant))]);
        _game.Script(Alice).QueueChoice(cards => [cards.Single(card => ReferenceEquals(card, bear))]);
        var casts = _game.Record<SpellCastEvent>();

        await _game.RunTurnAsync(Alice);

        drawn.Zone.Should().Be(ZoneType.Hand);
        Alice.Zones.Exile.GetCards().Should().Equal([land]);
        casts.Select(cast => cast.Spell.Card).Should().Equal(giant, bear);
        Alice.Zones.Battlefield.CardsView.Should().Contain([bear, giant]);
    }

    // ── Each player can't ───────────────────────────────────────────────

    [Fact]
    [ThreeSeatProof("Spirit of the Labyrinth", 1, Each)]
    public async Task SpiritOfTheLabyrinth_EachPlayerDrawsNoMoreThanOneCardATurn()
    {
        _game.Place(Alice, "Spirit of the Labyrinth");
        foreach (var player in Everyone) GiveLibrary(player, 3);

        var turn = 1;
        foreach (var player in Everyone)
        {
            // Divination: draw two cards.
            _game.SetTurn(player, StepStateType.PreCombatMain, turn++);
            var draw = _game.Place(player, "Divination", ZoneType.Hand);
            _game.AddMana(player, "2U");
            (await _game.CastAsync(player, draw)).Should().BeTrue();
            await _game.ResolveAsync();
        }

        foreach (var player in Everyone) player.Zones.Hand.Count.Should().Be(1, $"{player.Name} is a player too");
    }

    [Theory]
    [ThreeSeatCase("Eidolon of Rhetoric", 1, Each)]
    [ThreeSeatCase("Ethersworn Canonist", 1, Each)]
    public async Task EachPlayer_CastsOnlyOneSpellATurn(string card)
    {
        _game.Place(Alice, card);

        (await SecondCastsAsync()).Should().Equal([false, false, false], "each of the three players is held to one spell a turn");
    }

    [Fact]
    public async Task WithNoSuchPermanent_EachPlayerCastsASecondSpell() =>
        (await SecondCastsAsync()).Should().Equal(true, true, true);

    /// <summary>Each player casts two Lightning Bolts on their own turn;
    /// whether each second one was cast.</summary>
    private async Task<List<bool>> SecondCastsAsync()
    {
        var secondCasts = new List<bool>();
        var turn = 1;
        foreach (var player in Everyone)
        {
            _game.SetTurn(player, StepStateType.PreCombatMain, turn++);
            var first = _game.Place(player, "Lightning Bolt", ZoneType.Hand);
            var second = _game.Place(player, "Lightning Bolt", ZoneType.Hand);
            _game.AddMana(player, "RR");
            var other = ReferenceEquals(player, Bob) ? Carol : Bob;

            (await _game.CastAsync(player, first, other)).Should().BeTrue($"{player.Name}'s first spell this turn");
            await _game.ResolveAsync();
            secondCasts.Add(await _game.CastAsync(player, second, other));
            await _game.ResolveAsync();
        }
        return secondCasts;
    }

    // ── When you cast this spell ────────────────────────────────────────

    [Fact]
    [ThreeSeatProof("Scourge of the Skyclaves", 2, Each)]
    public async Task ScourgeOfTheSkyclaves_Kicked_EachPlayerLosesHalfTheirLifeRoundedUp()
    {
        await CastAsync("Lightning Bolt", "R", Bob);
        Bob.LifeTotal.Should().Be(17);
        var scourge = _game.Place(Alice, "Scourge of the Skyclaves", ZoneType.Hand);
        _game.AddMana(Alice, "1B4B");

        (await _game.ActAsync(Alice, new PriorityAction.CastSpell(scourge, [],
            AdditionalCosts: [Majik.Core.CardData.Factories.ScourgeOfTheSkyclavesFactory.BuildAdditionalCost(scourge)]))).Should().BeTrue();
        await _game.ResolveAsync();

        Alice.LifeTotal.Should().Be(10);
        Bob.LifeTotal.Should().Be(8, "he loses half of 17, rounded up");
        Carol.LifeTotal.Should().Be(10);
    }

    [Fact]
    [ThreeSeatProof("Bringer of the Last Gift", 2, Each)]
    public async Task BringerOfTheLastGift_Cast_EachPlayerSacrificesTheirCreaturesAndReturnsTheirDead()
    {
        var buried = GiveEach("Colossal Dreadmaw", ZoneType.Graveyard);
        var living = GiveEach("Grizzly Bears");
        var bringer = _game.Place(Alice, "Bringer of the Last Gift", ZoneType.Hand);
        _game.AddMana(Alice, "6BB");

        (await _game.CastAsync(Alice, bringer)).Should().BeTrue();
        await _game.ResolveAsync();

        bringer.Zone.Should().Be(ZoneType.Battlefield);
        foreach (var card in living.Values) card.Zone.Should().Be(ZoneType.Graveyard, $"{card.Owner!.Name} is a player too");
        foreach (var card in buried.Values) card.Zone.Should().Be(ZoneType.Battlefield, $"{card.Owner!.Name} is a player too");
    }

    [Fact]
    [ThreeSeatProof("Vivien's Stampede", 2, Each)]
    public async Task ViviensStampede_DrawsForTheThirdSeatDealtCombatDamageToo()
    {
        GiveLibrary(Alice, 5);
        var attackers = Enumerable.Range(0, 2).Select(_ => (Creature)_game.Place(Alice, "Grizzly Bears")).ToList();
        attackers.ForEach(a => a.ClearSummoningSickness());
        var stampede = _game.Place(Alice, "Vivien's Stampede", ZoneType.Hand);
        _game.Script(Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            _game.AddMana(Alice, "4GG");
            return new PriorityAction.CastSpell(stampede, []);
        });
        _game.Script(Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(attackers[0], Bob), new AttackerDeclaration(attackers[1], Carol)]));

        await _game.RunTurnAsync(Alice);

        Alice.Zones.Hand.GetCards().Should().HaveCount(3, "the turn's draw, and one each for Bob and Carol");
    }
}
