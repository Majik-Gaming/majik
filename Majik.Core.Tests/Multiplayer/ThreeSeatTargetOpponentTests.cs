using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// #4813 — every "target opponent" line of a playable implemented card, at a
/// table of three (CR 102.2, 115.1): both opponents are offered as the target,
/// the controller is not, and only the chosen one is affected (CR 608.2b).
/// Carol, the third seat, is always the one chosen: a "the other player"
/// shortcut reaches Bob. Each proof plays the card built by name in a real
/// game and is claimed in <c>three-seat-proofs.tsv</c>.
/// </summary>
public class ThreeSeatTargetOpponentTests
{
    private const OpponentWordings Target = OpponentWordings.TargetOpponent;

    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    /// <summary>The one request for a player that Alice was asked: it offered
    /// Bob and Carol, and not Alice (CR 102.2: an opponent is another player).</summary>
    private void BothOpponentsWereOffered() =>
        _game.Script(Alice).TargetRequestsSeen
            .Where(r => r.LegalCandidates.Count > 0 && r.LegalCandidates.All(c => c is Player))
            .Should().ContainSingle("the line has one \"target opponent\"")
            .Which.LegalCandidates.Should().BeEquivalentTo([Bob, Carol]);

    private void GiveLibrary(Player player, int cards, string name = "Island")
    {
        for (var i = 0; i < cards; i++) _game.Place(player, name, ZoneType.Library);
    }

    private async Task<Card> CastAsync(string spell, string mana, params object[] targets)
    {
        var card = _game.Place(Alice, spell, ZoneType.Hand);
        _game.AddMana(Alice, mana);
        (await _game.CastAsync(Alice, card, targets)).Should().BeTrue($"{spell} is cast");
        await _game.ResolveAsync();
        return card;
    }

    /// <summary>A spell of Alice's that does <paramref name="what"/> as it resolves.</summary>
    private async Task ResolveAsync(Action what)
    {
        _game.PushSpell(Alice, new Sorcery("Probe", "{0}"), new Effect("probe", what));
        await _game.ResolveAsync();
    }

    // ── That player's next untap step (CR 502.3, 611.2c) ────────────────

    [Fact]
    [ThreeSeatProof("Exhaustion", 1, Target)]
    public async Task Exhaustion_HoldsOnlyTheChosenOpponent()
    {
        var bobs = (Permanent)_game.Place(Bob, "Grizzly Bears");
        var carols = (Permanent)_game.Place(Carol, "Grizzly Bears");
        GiveLibrary(Bob, 1);
        GiveLibrary(Carol, 1);
        _game.SetTurn(Alice);

        await CastAsync("Exhaustion", "2U", Carol);

        BothOpponentsWereOffered();
        using (_game.Game.EnterScope())
        {
            Fx.Tap(bobs, Bob);
            Fx.Tap(carols, Carol);
        }

        await _game.RunTurnAsync(Bob, 2);
        await _game.RunTurnAsync(Carol, 3);
        bobs.IsTapped.Should().BeFalse("the chosen opponent is Carol");
        carols.IsTapped.Should().BeTrue("Carol's next untap step");
    }

    // ── When this enters: the target's hand ─────────────────────────────

    [Theory]
    [ThreeSeatCase("Brain Maggot", 1, Target, ZoneType.Exile)]
    [ThreeSeatCase("Deep-Cavern Bat", 2, Target, ZoneType.Exile)]
    [ThreeSeatCase("Grief", 2, Target, ZoneType.Graveyard)]
    [ThreeSeatCase("Hostile Investigator", 1, Target, ZoneType.Graveyard)]
    [ThreeSeatCase("Kitesail Freebooter", 2, Target, ZoneType.Exile)]
    [ThreeSeatCase("Severance Priest", 2, Target, ZoneType.Exile)]
    [ThreeSeatCase("Skullcap Snail", 1, Target, ZoneType.Exile)]
    [ThreeSeatCase("Thought-Knot Seer", 1, Target, ZoneType.Exile)]
    [ThreeSeatCase("Tidehollow Sculler", 1, Target, ZoneType.Exile)]
    public async Task WhenItEnters_ACardLeavesTheTargetedOpponentsHand(string card, ZoneType to)
    {
        var bobs = _game.Place(Bob, "Lightning Bolt", ZoneType.Hand);
        var carols = _game.Place(Carol, "Lightning Bolt", ZoneType.Hand);
        _game.Script(Alice).QueueTargets([Carol]);
        _game.Enter(Alice, card);

        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        carols.Zone.Should().Be(to, "Carol was the target");
        bobs.Zone.Should().Be(ZoneType.Hand, "Bob was not");
    }

    // ── When this enters: life ──────────────────────────────────────────

    [Fact]
    [ThreeSeatProof("Nihilistic Glee", 1, Target)]
    public async Task DiscardingToNihilisticGleeDrainsTheChosenOpponent()
    {
        using var game = _game;
        var glee = game.Place(Alice, "Nihilistic Glee");
        var discard = game.Place(Alice, "Swamp", ZoneType.Hand);
        var drain = glee.Abilities.OfType<ActivatedAbility>().Single(ability => ability.TargetRequests.Count != 0);
        game.AddMana(Alice, "2B");
        game.Script(Alice).QueueFromHand(_ => discard);

        (await game.ActivateAsync(Alice, drain, Carol)).Should().BeTrue();
        await game.ResolveAsync();

        BothOpponentsWereOffered();
        discard.Zone.Should().Be(ZoneType.Graveyard);
        game.Players.Select(player => player.LifeTotal).Should().Equal(21, 20, 19);
    }

    [Theory]
    [ThreeSeatCase("Bristling Backwoods", 2, Target)]
    [ThreeSeatCase("Creosote Heath", 2, Target)]
    [ThreeSeatCase("Eroded Canyon", 2, Target)]
    [ThreeSeatCase("Forlorn Flats", 2, Target)]
    [ThreeSeatCase("Jagged Barrens", 2, Target)]
    [ThreeSeatCase("Lonely Arroyo", 2, Target)]
    [ThreeSeatCase("Lush Oasis", 2, Target)]
    public async Task WhenTheDesertEnters_ItDamagesTheChosenOpponent(string name)
    {
        using var game = _game;
        game.Script(Alice).QueueTargets([Carol]);
        var damage = game.Record<DamageDealtEvent>();
        var land = await game.EnterAsync(Alice, name);
        damage.Should().BeEmpty();

        await game.ResolveAsync();

        BothOpponentsWereOffered();
        var hit = damage.Should().ContainSingle().Which;
        hit.SourceCard.Should().BeSameAs(land);
        hit.TargetPlayer.Should().BeSameAs(Carol);
        hit.Amount.Should().Be(1);
        hit.DamageType.Should().Be(DamageType.Ability);
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 20, 19);
    }

    [Theory]
    [ThreeSeatCase("Festering Gulch", 2, Target, 1)]
    [ThreeSeatCase("Geralf's Messenger", 2, Target, 2)]
    [ThreeSeatCase("Shaman of the Pack", 1, Target, 1)]
    [ThreeSeatCase("Soured Springs", 2, Target, 1)]
    public async Task WhenItEnters_TheTargetedOpponentLosesLife(string card, int lost)
    {
        _game.Script(Alice).QueueTargets([Carol]);
        _game.Enter(Alice, card);

        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        Carol.LifeTotal.Should().Be(20 - lost);
        Bob.LifeTotal.Should().Be(20, "one opponent was targeted, not each");
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Archon of Cruelty", 2, Target)]
    public async Task ArchonOfCruelty_TheTargetedOpponentSacrificesDiscardsAndLosesThree()
    {
        GiveLibrary(Alice, 1);
        var bobsCreature = _game.Place(Bob, "Grizzly Bears");
        var bobsCard = _game.Place(Bob, "Island", ZoneType.Hand);
        var carolsCreature = _game.Place(Carol, "Grizzly Bears");
        var carolsCard = _game.Place(Carol, "Island", ZoneType.Hand);
        _game.Script(Alice).QueueTargets([Carol]);
        _game.Enter(Alice, "Archon of Cruelty");

        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        carolsCreature.Zone.Should().Be(ZoneType.Graveyard);
        carolsCard.Zone.Should().Be(ZoneType.Graveyard);
        Carol.LifeTotal.Should().Be(17);
        bobsCreature.Zone.Should().Be(ZoneType.Battlefield);
        bobsCard.Zone.Should().Be(ZoneType.Hand);
        Bob.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(23);
        Alice.Zones.Hand.Count.Should().Be(1);
    }

    [Fact]
    [ThreeSeatProof("Archon of Cruelty", 2, Target)]
    public async Task ArchonOfCruelty_WhenItAttacksOneOpponent_TheOtherMayBeTheTarget()
    {
        foreach (var player in _game.Players) GiveLibrary(player, 2);
        var archon = (Creature)_game.Place(Alice, "Archon of Cruelty");
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(archon, Bob)]));
        _game.Script(Alice).QueueTargets([Carol]);

        await _game.RunTurnAsync(Alice);

        BothOpponentsWereOffered();
        Carol.LifeTotal.Should().Be(17, "the target need not be the defending player");
        Bob.LifeTotal.Should().Be(14, "the Archon's combat damage and nothing else");
    }

    [Fact]
    [ThreeSeatProof("Hollow Marauder", 3, Target)]
    [ThreeSeatProof("Hollow Marauder", 3, OpponentWordings.AnOpponent)]
    public async Task HollowMarauder_OneTargetedOpponentDiscards_AndTheOtherDoesNot()
    {
        GiveLibrary(Alice, 2);
        var bobs = _game.Place(Bob, "Island", ZoneType.Hand);
        var carols = _game.Place(Carol, "Island", ZoneType.Hand);
        _game.Script(Alice).QueueTargets([Carol]);
        _game.Enter(Alice, "Hollow Marauder");

        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        carols.Zone.Should().Be(ZoneType.Graveyard);
        bobs.Zone.Should().Be(ZoneType.Hand, "any number of target opponents: Bob was not one");
        Alice.Zones.Hand.Count.Should().Be(1, "one of those opponents discarded no card of mana value 4 or more");
    }

    [Fact]
    [ThreeSeatProof("Hollow Marauder", 3, Target)]
    [ThreeSeatProof("Hollow Marauder", 3, OpponentWordings.AnOpponent)]
    public async Task HollowMarauder_BothOpponentsMayBeTargets_AndADrawIsCountedForEach()
    {
        GiveLibrary(Alice, 2);
        var bobs = _game.Place(Bob, "Island", ZoneType.Hand);
        var carols = _game.Place(Carol, "Colossal Dreadmaw", ZoneType.Hand);
        _game.Script(Alice).QueueTargets([Bob, Carol]);
        _game.Enter(Alice, "Hollow Marauder");

        await _game.ResolveAsync();

        bobs.Zone.Should().Be(ZoneType.Graveyard);
        carols.Zone.Should().Be(ZoneType.Graveyard);
        Alice.Zones.Hand.Count.Should().Be(1, "Bob discarded a land; Carol discarded a card of mana value 6");
    }

    [Fact]
    [ThreeSeatProof("Suncleanser", 1, Target, 2)]
    public async Task Suncleanser_TheTargetedOpponentLosesAllCounters()
    {
        Bob.PoisonCounters = 3;
        Carol.PoisonCounters = 3;
        // A game builds the second mode: the first is never offered (#4959).
        _game.Script(Alice).QueueTargets([]);
        _game.Script(Alice).QueueTargets([Carol]);
        _game.Enter(Alice, "Suncleanser");

        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        Carol.PoisonCounters.Should().Be(0);
        Bob.PoisonCounters.Should().Be(3, "Bob was not the target");

        // "That player can't get counters": Carol only.
        await ResolveAsync(() =>
        {
            Carol.AddPoisonCounters(1);
            Bob.AddPoisonCounters(1);
        });

        Carol.PoisonCounters.Should().Be(0);
        Bob.PoisonCounters.Should().Be(4);
    }

    [Fact]
    [ThreeSeatProof("Tourach, Dread Cantor", 4, Target)]
    public async Task Tourach_Kicked_TheTargetedOpponentDiscardsTwoAtRandom()
    {
        GiveHand(Bob, 2);
        GiveHand(Carol, 2);
        var tourach = _game.Place(Alice, "Tourach, Dread Cantor", ZoneType.Hand);
        _game.AddMana(Alice, "1BBB");
        _game.Script(Alice).QueueTargets([Carol]);

        (await _game.ActAsync(Alice, new PriorityAction.CastSpell(tourach, [],
            AdditionalCosts: [Majik.Core.CardData.Factories.TourachDreadCantorFactory.BuildAdditionalCost(tourach)]))).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        Carol.Zones.Hand.Count.Should().Be(0);
        Bob.Zones.Hand.Count.Should().Be(2);
    }

    private void GiveHand(Player player, int cards)
    {
        for (var i = 0; i < cards; i++) _game.Place(player, "Island", ZoneType.Hand);
    }

    // ── When this leaves, dies, or something else happens ───────────────

    [Fact]
    [ThreeSeatProof("Thought-Knot Seer", 2, Target)]
    public async Task ThoughtKnotSeer_WhenItLeaves_TheTargetedOpponentDraws()
    {
        GiveLibrary(Bob, 1);
        GiveLibrary(Carol, 1);
        var seer = _game.Place(Alice, "Thought-Knot Seer");
        var path = _game.Place(Alice, "Path to Exile", ZoneType.Hand);
        _game.AddMana(Alice, "W");
        _game.Script(Alice).QueueTargets([seer]);
        _game.Script(Alice).QueueYesNo(false); // Path to Exile's land search
        _game.Script(Alice).QueueTargets([Carol]);

        (await _game.ActAsync(Alice, new PriorityAction.CastSpell(path, []))).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        Carol.Zones.Hand.Count.Should().Be(1);
        Bob.Zones.Hand.Count.Should().Be(0);
    }

    [Fact]
    [ThreeSeatProof("Vengeful Bloodwitch", 1, Target)]
    public async Task VengefulBloodwitch_WhenACreatureOfYoursDies_TheTargetedOpponentLosesOne()
    {
        _game.Place(Alice, "Vengeful Bloodwitch");
        var bears = _game.Place(Alice, "Grizzly Bears");
        var bolt = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        _game.AddMana(Alice, "R");
        _game.Script(Alice).QueueTargets([bears]);
        _game.Script(Alice).QueueTargets([Carol]);

        (await _game.ActAsync(Alice, new PriorityAction.CastSpell(bolt, []))).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        Carol.LifeTotal.Should().Be(19);
        Bob.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(21);
    }

    [Fact]
    [ThreeSeatProof("Susurian Voidborn", 1, Target)]
    public async Task SusurianVoidborn_WhenACreatureOfYoursDies_TheTargetedOpponentLosesOne()
    {
        _game.Place(Alice, "Susurian Voidborn");
        var bears = _game.Place(Alice, "Grizzly Bears");
        var bolt = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        _game.AddMana(Alice, "R");
        _game.Script(Alice).QueueTargets([bears]);
        _game.Script(Alice).QueueTargets([Carol]);

        (await _game.ActAsync(Alice, new PriorityAction.CastSpell(bolt, []))).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        Carol.LifeTotal.Should().Be(19);
        Bob.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(21);
    }

    [Fact]
    [ThreeSeatProof("Disciple of the Vault", 1, Target)]
    public async Task DiscipleOfTheVault_WhenAnArtifactGoesToAGraveyard_TheTargetedOpponentLosesOne()
    {
        _game.Place(Alice, "Disciple of the Vault");
        var memnite = _game.Place(Alice, "Memnite");
        var bolt = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        _game.AddMana(Alice, "R");
        _game.Script(Alice).QueueTargets([memnite]);
        _game.Script(Alice).QueueTargets([Carol]);
        _game.Script(Alice).QueueYesNo(true);

        (await _game.ActAsync(Alice, new PriorityAction.CastSpell(bolt, []))).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        Carol.LifeTotal.Should().Be(19);
        Bob.LifeTotal.Should().Be(20);
    }

    [Theory]
    [ThreeSeatCase("Enduring Tenacity", 1, Target)]
    [ThreeSeatCase("Sanguine Bond", 1, Target)]
    [ThreeSeatCase("Vito, Thorn of the Dusk Rose", 1, Target)]
    public async Task WhenYouGainLife_TheTargetedOpponentLosesThatMuch(string card)
    {
        _game.Place(Alice, card);
        _game.Script(Alice).QueueTargets([Carol]);

        await ResolveAsync(() => Fx.GainLife(Alice, 3));

        BothOpponentsWereOffered();
        Carol.LifeTotal.Should().Be(17);
        Bob.LifeTotal.Should().Be(20, "one opponent was targeted, not each");
        Alice.LifeTotal.Should().Be(23);
    }

    [Fact]
    [ThreeSeatProof("Iridescent Vinelasher", 2, Target)]
    public async Task IridescentVinelasher_Landfall_DamagesTheTargetedOpponent()
    {
        _game.Place(Alice, "Iridescent Vinelasher");
        _game.Script(Alice).QueueTargets([Carol]);
        _game.Enter(Alice, "Forest");

        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        Carol.LifeTotal.Should().Be(19);
        Bob.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Hired Claw", 1, Target)]
    public async Task HiredClaw_WhenYouAttackWithALizard_DamagesTheTargetedOpponent()
    {
        foreach (var player in _game.Players) GiveLibrary(player, 2);
        var claw = (Creature)_game.Place(Alice, "Hired Claw");
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(claw, Bob)]));
        _game.Script(Alice).QueueTargets([Carol]);

        await _game.RunTurnAsync(Alice);

        BothOpponentsWereOffered();
        Carol.LifeTotal.Should().Be(19, "the trigger's target need not be the defending player");
        Bob.LifeTotal.Should().Be(19, "the Claw's combat damage and nothing else");
    }

    // ── When you cast this spell ────────────────────────────────────────

    [Fact]
    [ThreeSeatProof("Oblivion Sower", 1, Target)]
    public async Task OblivionSower_TheTargetedOpponentExilesTheirTopFour_AndYouTakeTheirLands()
    {
        GiveLibrary(Bob, 5, "Forest");
        GiveLibrary(Carol, 5, "Forest");
        _game.Place(Bob, "Forest", ZoneType.Exile); // a land Bob owns in exile is not "that player's"
        var sower = _game.Place(Alice, "Oblivion Sower", ZoneType.Hand);
        _game.AddMana(Alice, "6");
        _game.Script(Alice).QueueTargets([Carol]);
        _game.Script(Alice).QueueChoice(lands => lands);

        (await _game.ActAsync(Alice, new PriorityAction.CastSpell(sower, []))).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        Carol.Zones.Library.Count.Should().Be(1);
        Bob.Zones.Library.Count.Should().Be(5);
        _game.Players.SelectMany(p => p.Zones.Battlefield.GetCards()).Where(c => c.Name == "Forest")
            .Should().HaveCount(4, "Carol's four exiled lands were chosen")
            .And.OnlyContain(c => ReferenceEquals(c.Controller, Alice) && ReferenceEquals(c.Owner, Carol));
    }

    // ── Spells ──────────────────────────────────────────────────────────

    [Fact]
    [ThreeSeatProof("Bump in the Night", 1, Target)]
    public async Task BumpInTheNight_TheTargetedOpponentLosesThree()
    {
        await CastAsync("Bump in the Night", "B", Carol);

        BothOpponentsWereOffered();
        Carol.LifeTotal.Should().Be(17);
        Bob.LifeTotal.Should().Be(20);
    }

    [Theory]
    [ThreeSeatCase("Kiss of Death", 1, Target, "4BB", 4)]
    [ThreeSeatCase("Stolen Grain", 1, Target, "4BB", 5)]
    [ThreeSeatCase("Vampiric Touch", 1, Target, "2B", 2)]
    public async Task ADrainSpell_DamagesTheTargetedOpponent_AndYouGainThatMuch(string spell, string mana, int amount)
    {
        await CastAsync(spell, mana, Carol);

        BothOpponentsWereOffered();
        Carol.LifeTotal.Should().Be(20 - amount);
        Bob.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(20 + amount);
    }

    [Fact]
    [ThreeSeatProof("Mind Sculpt", 1, Target)]
    public async Task MindSculpt_TheTargetedOpponentMillsSeven()
    {
        GiveLibrary(Bob, 8);
        GiveLibrary(Carol, 8);

        await CastAsync("Mind Sculpt", "1U", Carol);

        BothOpponentsWereOffered();
        Carol.Zones.Graveyard.Count.Should().Be(7);
        Bob.Zones.Graveyard.Count.Should().Be(0);
    }

    [Theory]
    [ThreeSeatCase("Brainbite", 1, Target, "2UB", "Grizzly Bears")]
    [ThreeSeatCase("Coercion", 1, Target, "2B", "Island")]
    [ThreeSeatCase("Despise", 1, Target, "B", "Grizzly Bears")]
    [ThreeSeatCase("Duress", 1, Target, "B", "Lightning Bolt")]
    [ThreeSeatCase("Harsh Scrutiny", 1, Target, "B", "Grizzly Bears")]
    [ThreeSeatCase("Ostracize", 1, Target, "B", "Grizzly Bears")]
    [ThreeSeatCase("Pilfer", 1, Target, "1B", "Lightning Bolt")]
    [ThreeSeatCase("Thought Erasure", 1, Target, "UB", "Lightning Bolt")]
    public async Task ADiscardSpell_TakesACardFromTheTargetedOpponentsHand(string spell, string mana, string held)
    {
        var bobs = _game.Place(Bob, held, ZoneType.Hand);
        var carols = _game.Place(Carol, held, ZoneType.Hand);
        if (spell is "Brainbite" or "Harsh Scrutiny" or "Thought Erasure") GiveLibrary(Alice, 1);

        await CastAsync(spell, mana, Carol);

        BothOpponentsWereOffered();
        carols.Zone.Should().Be(ZoneType.Graveyard);
        bobs.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [ThreeSeatCase("Auntie's Sentence", 1, Target, 0, "1B", 1, ModeArgument = 0)]
    [ThreeSeatCase("Cerebral Confiscation", 1, Target, 0, "2B", 2, ModeArgument = 0)]
    [ThreeSeatCase("Cerebral Confiscation", 1, Target, 1, "2B", 1, ModeArgument = 0)]
    public async Task AModalDiscardAffectsOnlyTheChosenOpponent(string spell, int mode, string mana, int discarded)
    {
        var bobs = _game.Place(Bob, "Grizzly Bears", ZoneType.Hand);
        var creature = _game.Place(Carol, "Grizzly Bears", ZoneType.Hand);
        var land = _game.Place(Carol, "Forest", ZoneType.Hand);
        _game.Script(Alice).QueueMode(mode);

        await CastAsync(spell, mana, Carol);

        BothOpponentsWereOffered();
        Assert.Equal(ZoneType.Hand, bobs.Zone);
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.Equal(discarded == 2 ? ZoneType.Graveyard : ZoneType.Hand, land.Zone);
    }

    [Fact]
    [ThreeSeatProof("Second Sight", 1, Target, 1)]
    public async Task SecondSightReordersOnlyTheChosenOpponentsLibrary()
    {
        GiveLibrary(Bob, 3);
        GiveLibrary(Carol, 3);
        var bobs = Bob.Zones.Library.CardsView.ToArray();
        var carols = Carol.Zones.Library.CardsView.ToArray();
        _game.Script(Alice).QueueMode(0);
        _game.Script(Alice).QueueChoice(options =>
        {
            Assert.Equal(carols, options.Cast<ICard>());
            return options.Reverse().ToArray();
        });

        await CastAsync("Second Sight", "2U", Carol);

        BothOpponentsWereOffered();
        Assert.Equal(bobs, Bob.Zones.Library.CardsView);
        Assert.Equal(carols.Reverse(), Carol.Zones.Library.CardsView);
    }

    [Fact]
    [ThreeSeatProof("Bedeck // Bedazzle", 2, Target)]
    public async Task BedazzleDestroysALandAndCanDamageTheThirdSeat()
    {
        var land = _game.Place(Bob, "Karakas");
        var walker = await _game.EnterAsync(Bob, "Jace Beleren");
        var card = _game.Place(Alice, "Bedeck // Bedazzle", ZoneType.Hand);
        _game.AddMana(Alice, "4BR");
        _game.Script(Alice).QueueTargets([land]);
        _game.Script(Alice).QueueTargets([Carol]);
        var right = new SplitCardCastCost(SplitCards.For(card)!, fused: false);

        Assert.True(await _game.ActAsync(Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: right)));
        _game.Script(Alice).TargetRequestsSeen[1].LegalCandidates.Should().BeEquivalentTo(new object[] { Bob, Carol, walker });
        await _game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(18, Carol.LifeTotal);
        Assert.Equal(20, Alice.LifeTotal);
        Assert.Equal(20, Bob.LifeTotal);
    }

    [Theory]
    [ThreeSeatCase("Appetite for Brains", 1, Target, "B", "Hill Giant")]
    [ThreeSeatCase("Castigate", 1, Target, "WB", "Grizzly Bears")]
    [ThreeSeatCase("Intimidation Tactics", 1, Target, "B", "Grizzly Bears")]
    public async Task ARevealSpell_ExilesACardFromTheTargetedOpponentsHand(string spell, string mana, string held)
    {
        var bobs = _game.Place(Bob, held, ZoneType.Hand);
        var carols = _game.Place(Carol, held, ZoneType.Hand);

        await CastAsync(spell, mana, Carol);

        BothOpponentsWereOffered();
        carols.Zone.Should().Be(ZoneType.Exile);
        bobs.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    [ThreeSeatProof("Tribute to Hunger", 1, Target)]
    public async Task TributeToHunger_TheTargetedOpponentSacrifices_AndYouGainItsToughness()
    {
        var bobs = _game.Place(Bob, "Grizzly Bears");
        var carols = _game.Place(Carol, "Colossal Dreadmaw");

        await CastAsync("Tribute to Hunger", "2B", Carol);

        BothOpponentsWereOffered();
        carols.Zone.Should().Be(ZoneType.Graveyard);
        bobs.Zone.Should().Be(ZoneType.Battlefield);
        Alice.LifeTotal.Should().Be(26, "the Dreadmaw's toughness is 6");
    }

    [Fact]
    [ThreeSeatProof("Ebony Charm", 1, Target, 1)]
    public async Task EbonyCharm_OnlyTheChosenOpponentLosesLife()
    {
        _game.Script(Alice).QueueMode(0);

        await CastAsync("Ebony Charm", "B", Carol);

        BothOpponentsWereOffered();
        Alice.LifeTotal.Should().Be(21);
        Bob.LifeTotal.Should().Be(20);
        Carol.LifeTotal.Should().Be(19);
    }

    [Fact]
    [ThreeSeatProof("Wail of War", 1, Target, 1)]
    public async Task WailOfWar_TheTargetedOpponentsCreaturesShrink()
    {
        var bobs = (Creature)_game.Place(Bob, "Grizzly Bears");
        var carols = (Creature)_game.Place(Carol, "Grizzly Bears");
        var mine = (Creature)_game.Place(Alice, "Grizzly Bears");
        _game.Script(Alice).QueueMode(0);

        await CastAsync("Wail of War", "2B", Carol);

        BothOpponentsWereOffered();
        carols.Power.Should().Be(1);
        carols.Toughness.Should().Be(1);
        bobs.Power.Should().Be(2);
        mine.Power.Should().Be(2);
    }

    [Fact]
    [ThreeSeatProof("Gifts Ungiven", 1, Target)]
    public async Task GiftsUngiven_TheTargetedOpponentChoosesTheTwo()
    {
        var bolt = _game.Place(Alice, "Lightning Bolt", ZoneType.Library);
        var bears = _game.Place(Alice, "Grizzly Bears", ZoneType.Library);
        var island = _game.Place(Alice, "Island", ZoneType.Library);
        var forest = _game.Place(Alice, "Forest", ZoneType.Library);
        // Carol's two are the last two found; Bob, were he asked, would name the first two.
        _game.Script(Carol).QueueChoice(cards => cards.Where(c => ReferenceEquals(c, island) || ReferenceEquals(c, forest)).ToList());
        _game.Script(Bob).QueueChoice(cards => cards.Where(c => ReferenceEquals(c, bolt) || ReferenceEquals(c, bears)).ToList());

        await CastAsync("Gifts Ungiven", "3U", Carol);

        BothOpponentsWereOffered();
        island.Zone.Should().Be(ZoneType.Graveyard, "Carol chose it");
        forest.Zone.Should().Be(ZoneType.Graveyard, "Carol chose it");
        bolt.Zone.Should().Be(ZoneType.Hand);
        bears.Zone.Should().Be(ZoneType.Hand);
    }

    // ── Activated abilities ─────────────────────────────────────────────

    [Fact]
    [ThreeSeatProof("Eriette's Tempting Apple", 3, Target)]
    public async Task EriettesTemptingApple_DamagesTheTargetedOpponent()
    {
        var apple = _game.Place(Alice, "Eriette's Tempting Apple");
        var ability = apple.Abilities.OfType<ActivatedAbility>().Single(a => a.TargetRequests.Count == 1);
        _game.AddMana(Alice, "2");

        (await _game.ActivateAsync(Alice, ability, Carol)).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        Alice.LifeTotal.Should().Be(20);
        Bob.LifeTotal.Should().Be(20);
        Carol.LifeTotal.Should().Be(17);
        apple.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ThreeSeatProof("Loran of the Third Path", 3, Target)]
    public async Task Loran_YouAndTheTargetedOpponentEachDraw()
    {
        GiveLibrary(Alice, 1);
        GiveLibrary(Bob, 1);
        GiveLibrary(Carol, 1);
        var loran = _game.Place(Alice, "Loran of the Third Path");

        (await _game.ActivateAsync(Alice, loran.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility), Carol))
            .Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        Alice.Zones.Hand.Count.Should().Be(1);
        Carol.Zones.Hand.Count.Should().Be(1);
        Bob.Zones.Hand.Count.Should().Be(0);
    }

    [Fact]
    [ThreeSeatProof("The Stone Brain", 1, Target)]
    public async Task TheStoneBrain_SearchesTheTargetedOpponentsZones()
    {
        GiveLibrary(Bob, 2);
        GiveLibrary(Carol, 2);
        var bobs = _game.Place(Bob, "Lightning Bolt", ZoneType.Hand);
        var inHand = _game.Place(Carol, "Lightning Bolt", ZoneType.Hand);
        var inGraveyard = _game.Place(Carol, "Lightning Bolt", ZoneType.Graveyard);
        var inLibrary = _game.Place(Carol, "Lightning Bolt", ZoneType.Library);
        var brain = _game.Place(Alice, "The Stone Brain");
        _game.AddMana(Alice, "2");
        _game.Script(Alice).QueueCardName("Lightning Bolt");

        (await _game.ActivateAsync(Alice, brain.Abilities.OfType<IActivatedAbility>().Single(a => a is not IManaAbility), Carol))
            .Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsWereOffered();
        inHand.Zone.Should().Be(ZoneType.Exile);
        inGraveyard.Zone.Should().Be(ZoneType.Exile);
        inLibrary.Zone.Should().Be(ZoneType.Exile);
        bobs.Zone.Should().Be(ZoneType.Hand, "Bob was not the target");
        Carol.Zones.Hand.Count.Should().Be(1, "she draws for the one card exiled from her hand");
    }
}
