using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// #4812 — every "each opponent" line of an implemented card, at a table of
/// three (CR 102.2, 102.3): the effect reaches Bob and Carol, and not Alice.
/// Carol, the third seat, is the one a "the other player" shortcut misses.
/// Each proof plays the card built by name in a real game and is claimed in
/// <c>three-seat-proofs.tsv</c>.
/// </summary>
public class ThreeSeatEachOpponentTests
{
    private const OpponentWordings Each = OpponentWordings.EachOpponent;

    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    private void BothOpponentsAreAt(int life, string because = "")
    {
        Bob.LifeTotal.Should().Be(life, because);
        Carol.LifeTotal.Should().Be(life, "Carol is an opponent too (CR 102.3)");
    }

    /// <summary>The card's first activated ability that is not a mana ability.</summary>
    private static IActivatedAbility Activated(Card card) =>
        card.Abilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility);

    private async Task LoyaltyAsync(Card walker, int change, params object[] targets)
    {
        var ability = walker.Abilities.OfType<LoyaltyAbility>().Single(a => a.LoyaltyChange == change);
        foreach (var t in targets) _game.Script(Alice).QueueTargets([t]);
        await _game.ActAsync(Alice, new PriorityAction.ActivateLoyaltyAbility(ability, []));
        await _game.ResolveAsync();
    }

    /// <summary>Alice's Lightning Bolt on her own <paramref name="creature"/>:
    /// a spell cast and a creature's death that touch no opponent.</summary>
    private async Task BoltAsync(Card creature)
    {
        var bolt = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        _game.AddMana(Alice, "R");
        (await _game.CastAsync(Alice, bolt, creature)).Should().BeTrue();
        await _game.ResolveAsync();
    }

    private void GiveLibrary(Player player, int cards)
    {
        for (var i = 0; i < cards; i++) _game.Place(player, "Island", ZoneType.Library);
    }

    [Fact]
    [ThreeSeatProof("Hawkeye's Bow", 2, Each)]
    public async Task HawkeyesBowUsesTheTappingCreatureAsTheDamageSource()
    {
        var bow = (Permanent)_game.Place(Alice, "Hawkeye's Bow");
        var creature = (Permanent)_game.Place(Alice, "Grizzly Bears");
        bow.AttachTo(creature);
        var hits = _game.Record<DamageDealtEvent>();

        using (_game.Game.EnterScope())
        {
            creature.ChangeController(Bob);
            Assert.True(Fx.Tap(creature, Bob));
        }
        await _game.ResolveAsync();

        Alice.LifeTotal.Should().Be(20);
        BothOpponentsAreAt(19);
        hits.Select(hit => hit.TargetPlayer).Should().BeEquivalentTo(new[] { Bob, Carol });
        hits.Should().OnlyContain(hit => hit.SourceCard == creature && hit.Amount == 1);
    }

    [Fact]
    [ThreeSeatProof("Dismantling Wave", 1, Each)]
    public async Task DismantlingWaveChoosesOnePermanentFromEachOpponent()
    {
        var own = _game.Place(Alice, "Mind Stone");
        var target = _game.Place(Bob, "Ornithopter");
        var spared = _game.Place(Bob, "Mind Stone");
        var third = _game.Place(Carol, "Glorious Anthem");
        var wave = _game.Place(Alice, "Dismantling Wave", ZoneType.Hand);
        _game.Script(Alice).QueueTargets([target]);
        _game.Script(Alice).QueueTargets([third]);
        _game.AddMana(Alice, "2W");

        Assert.True(await _game.CastAsync(Alice, wave));
        Assert.Equal(2, _game.Script(Alice).TargetRequestsSeen.Count);
        _game.Script(Alice).TargetRequestsSeen[0].LegalCandidates.Should().BeEquivalentTo(new[] { target, spared });
        Assert.Same(third, Assert.Single(_game.Script(Alice).TargetRequestsSeen[1].LegalCandidates));
        await _game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(ZoneType.Battlefield, spared.Zone);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(ZoneType.Graveyard, third.Zone);
    }

    [Fact]
    [ThreeSeatProof("Eshki, Temur's Roar", 1, OpponentWordings.EachOpponent)]
    public async Task EshkiDamagesBothOpponentsAfterPuttingTheCounter()
    {
        var source = (Permanent)_game.Place(Carol, "Eshki, Temur's Roar");
        GiveLibrary(Carol, 1);
        _game.SetTurn(Carol);
        var wurm = _game.Place(Carol, "Craw Wurm", ZoneType.Hand);
        _game.AddMana(Carol, "4GG");

        (await _game.CastAsync(Carol, wurm)).Should().BeTrue();
        await _game.ResolveAsync();

        source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        Carol.Zones.Hand.GetCards().Should().ContainSingle();
        Carol.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(17);
        Bob.LifeTotal.Should().Be(17);
    }

    [Fact]
    [ThreeSeatProof("Teapot Slinger", 2, Each)]
    public async Task SlingerDamagesBothOpponentsWhenTheThirdSeatExpendsFour()
    {
        var source = _game.Place(Carol, "Teapot Slinger");
        var hits = _game.Record<Majik.Core.Domain.DomainEvents.DamageDealtEvent>();
        _game.SetTurn(Carol);
        var giant = _game.Place(Carol, "Hill Giant", ZoneType.Hand);
        _game.AddMana(Carol, "3R");

        (await _game.CastAsync(Carol, giant)).Should().BeTrue();
        await _game.ResolveAsync();

        hits.Select(hit => hit.TargetPlayer).Should().BeEquivalentTo(new[] { Alice, Bob });
        hits.Should().OnlyContain(hit => hit.SourceCard == source && hit.Amount == 2);
        Carol.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(18);
        Bob.LifeTotal.Should().Be(18);
    }

    [Fact]
    [ThreeSeatProof("Firespitter Whelp", 2, Each)]
    public async Task WhelpDamagesBothOpponentsWhenTheThirdSeatCastsAnArtifact()
    {
        var source = _game.Place(Carol, "Firespitter Whelp");
        var hits = _game.Record<Majik.Core.Domain.DomainEvents.DamageDealtEvent>();
        _game.SetTurn(Carol);
        var ring = _game.Place(Carol, "Sol Ring", ZoneType.Hand);
        _game.AddMana(Carol, "R");

        (await _game.CastAsync(Carol, ring)).Should().BeTrue();
        await _game.ResolveAsync();

        hits.Select(hit => hit.TargetPlayer).Should().BeEquivalentTo(new[] { Alice, Bob });
        hits.Should().OnlyContain(hit => hit.SourceCard == source && hit.Amount == 1);
        Carol.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(19);
        Bob.LifeTotal.Should().Be(19);
    }

    [Fact]
    [ThreeSeatProof("Chandra's Ignition", 1, Each)]
    public async Task ChandrasIgnition_TheTargetCreatureDamagesBothOpponents()
    {
        var source = (Creature)_game.Place(Alice, "Grizzly Bears");
        var ignition = _game.Place(Alice, "Chandra's Ignition", ZoneType.Hand);
        _game.AddMana(Alice, "3RR");

        (await _game.CastAsync(Alice, ignition, source)).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsAreAt(18);
        Alice.LifeTotal.Should().Be(20);
        source.MarkedDamage.Should().Be(0);
    }

    [Fact]
    [ThreeSeatProof("Teferi, Time Raveler", 1, Each)]
    public async Task Teferi_EachOpponentCastsOnlyAtSorcerySpeed()
    {
        _game.Enter(Alice, "Teferi, Time Raveler");

        // The restriction is on both opponents and not on Alice…
        using (_game.Game.EnterScope())
        {
            Majik.Core.Rules.CastingRestrictions.MustCastAtSorcerySpeed(Bob).Should().BeTrue();
            Majik.Core.Rules.CastingRestrictions.MustCastAtSorcerySpeed(Carol).Should().BeTrue();
            Majik.Core.Rules.CastingRestrictions.MustCastAtSorcerySpeed(Alice).Should().BeFalse();
        }

        // …and their casts are held to it: it is Alice's turn.
        var refused = new List<bool>();
        foreach (var opponent in new[] { Bob, Carol })
        {
            var bolt = _game.Place(opponent, "Lightning Bolt", ZoneType.Hand);
            _game.AddMana(opponent, "R");
            refused.Add(!await _game.CastAsync(opponent, bolt, Alice));
        }
        refused.Should().Equal([true, true], "it is Alice's turn, and Bob and Carol are her opponents");
        // Alice is not an opponent of herself: her instant is cast.
        var mine = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        _game.AddMana(Alice, "R");
        (await _game.CastAsync(Alice, mine, Bob)).Should().BeTrue();
    }

    [Fact]
    [ThreeSeatProof("Narset, Parter of Veils", 1, Each)]
    public async Task Narset_EachOpponentDrawsNoMoreThanOneCardATurn()
    {
        _game.Enter(Alice, "Narset, Parter of Veils");
        foreach (var player in _game.Players) GiveLibrary(player, 3);

        foreach (var player in _game.Players)
        {
            // Divination: draw two cards.
            var draw = _game.Place(player, "Divination", ZoneType.Hand);
            _game.AddMana(player, "2U");
            _game.SetTurn(player);
            (await _game.CastAsync(player, draw)).Should().BeTrue();
            await _game.ResolveAsync();
        }

        Alice.Zones.Hand.Count.Should().Be(2);
        Bob.Zones.Hand.Count.Should().Be(1);
        Carol.Zones.Hand.Count.Should().Be(1);
    }

    [Fact]
    [ThreeSeatProof("Throne of the God-Pharaoh", 1, Each)]
    public async Task ThroneOfTheGodPharaoh_AtYourEndStep_EachOpponentLosesTheTappedCreatureCount()
    {
        _game.Place(Alice, "Throne of the God-Pharaoh");
        for (var i = 0; i < 2; i++) ((Permanent)_game.Place(Alice, "Grizzly Bears")).Tap();
        _game.Place(Alice, "Grizzly Bears");
        ((Permanent)_game.Place(Bob, "Grizzly Bears")).Tap();
        _game.SetTurn(Alice);

        await _game.BeginStepAsync(StepStateType.End);

        BothOpponentsAreAt(18);
        Alice.LifeTotal.Should().Be(20);
    }

    // ── When this enters ────────────────────────────────────────────────

    [Theory]
    [ThreeSeatCase("Cauldron Familiar", 1, Each, 1, 1)]
    [ThreeSeatCase("Voldaren Epicure", 1, Each, 1, 0)]
    [ThreeSeatCase("Gray Merchant of Asphodel", 1, Each, 2, 4)]
    public async Task WhenItEnters_EachOpponentLosesLife(string card, int lost, int gained)
    {
        _game.Enter(Alice, card);

        await _game.ResolveAsync();

        BothOpponentsAreAt(20 - lost);
        Alice.LifeTotal.Should().Be(20 + gained);
    }

    [Fact]
    [ThreeSeatProof("Grave Venerations", 3, Each)]
    public async Task GraveVenerations_WhenACreatureDies_EachOpponentLosesOne()
    {
        _game.Place(Alice, "Grave Venerations");
        var bears = (Card)_game.Place(Alice, "Grizzly Bears");

        _game.Leave(bears, ZoneType.Graveyard);
        await _game.ResolveAsync();

        BothOpponentsAreAt(19);
        Alice.LifeTotal.Should().Be(21);
    }

    [Fact]
    [ThreeSeatProof("Dominator Drone", 3, Each)]
    public async Task DominatorDrone_WithAnotherColorlessCreature_EachOpponentLosesTwo()
    {
        _game.Place(Alice, "Dominator Drone");
        _game.Enter(Alice, "Dominator Drone");

        await _game.ResolveAsync();

        BothOpponentsAreAt(18);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Burglar Rat", 1, Each)]
    public async Task BurglarRat_EachOpponentDiscards()
    {
        _game.Place(Alice, "Island", ZoneType.Hand);
        _game.Place(Bob, "Island", ZoneType.Hand);
        _game.Place(Carol, "Island", ZoneType.Hand);
        _game.Enter(Alice, "Burglar Rat");

        await _game.ResolveAsync();

        Bob.Zones.Hand.Count.Should().Be(0);
        Carol.Zones.Hand.Count.Should().Be(0);
        Alice.Zones.Hand.Count.Should().Be(1);
    }

    [Fact]
    [ThreeSeatProof("Bandit's Talent", 1, Each)]
    public async Task BanditsTalent_EachOpponentDiscardsTwoUnlessTheyDiscardANonland()
    {
        // Bob holds only lands: two go. Carol holds a nonland: she discards it and keeps the rest.
        _game.Place(Bob, "Island", ZoneType.Hand);
        _game.Place(Bob, "Island", ZoneType.Hand);
        _game.Place(Bob, "Island", ZoneType.Hand);
        var bears = _game.Place(Carol, "Grizzly Bears", ZoneType.Hand);
        _game.Place(Carol, "Island", ZoneType.Hand);
        _game.Place(Carol, "Island", ZoneType.Hand);
        _game.Script(Carol).QueueFromHand(bears);
        _game.Enter(Alice, "Bandit's Talent");

        await _game.ResolveAsync();

        Bob.Zones.Hand.Count.Should().Be(1);
        Carol.Zones.Hand.Count.Should().Be(2);
        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ThreeSeatProof("Thieves' Guild Enforcer", 2, Each)]
    public async Task ThievesGuildEnforcer_EachOpponentMillsTwo()
    {
        GiveLibrary(Alice, 3);
        GiveLibrary(Bob, 3);
        GiveLibrary(Carol, 3);
        _game.Enter(Alice, "Thieves' Guild Enforcer");

        await _game.ResolveAsync();

        Bob.Zones.Graveyard.Count.Should().Be(2);
        Carol.Zones.Graveyard.Count.Should().Be(2);
        Alice.Zones.Graveyard.Count.Should().Be(0);
    }

    [Fact]
    [ThreeSeatProof("Kroxa, Titan of Death's Hunger", 2, Each)]
    public async Task Kroxa_EachOpponentDiscards_AndEachWhoDiscardedNoNonlandLosesThree()
    {
        // Bob discards a land and loses 3; Carol discards a nonland and loses nothing.
        _game.Place(Bob, "Island", ZoneType.Hand);
        _game.Place(Carol, "Grizzly Bears", ZoneType.Hand);
        _game.Enter(Alice, "Kroxa, Titan of Death's Hunger");

        await _game.ResolveAsync();

        Bob.Zones.Hand.Count.Should().Be(0);
        Carol.Zones.Hand.Count.Should().Be(0);
        Bob.LifeTotal.Should().Be(17);
        Carol.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Graveyard Trespasser // Graveyard Glutton", 2, Each)]
    public async Task GraveyardTrespasser_ExilingACreatureCard_EachOpponentLosesOne()
    {
        var bears = _game.Place(Bob, "Grizzly Bears", ZoneType.Graveyard);
        _game.Enter(Alice, "Graveyard Trespasser // Graveyard Glutton");

        await _game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Exile);
        BothOpponentsAreAt(19);
        Alice.LifeTotal.Should().Be(21);
    }

    // ── Whenever another object enters or leaves (the watched events) ───

    [Theory]
    [ThreeSeatCase("Boggart Cursecrafter", 2, Each, "Goblin Piker", false, 1)]
    [ThreeSeatCase("Curzon Dax, Bound by Blood", 1, Each, "Elvish Warrior", false, 1)]
    [ThreeSeatCase("Elas il-Kor, Sadistic Pilgrim", 3, Each, "Grizzly Bears", false, 1)]
    [ThreeSeatCase("Grim Guardian", 1, Each, "Glorious Anthem", true, 1)]
    [ThreeSeatCase("Marionette Apprentice", 2, Each, "Grizzly Bears", false, 1)]
    [ThreeSeatCase("Molten Gatekeeper", 1, Each, "Grizzly Bears", true, 1)]
    [ThreeSeatCase("Obyra, Dreaming Duelist", 3, Each, "Faerie Miscreant", true, 1)]
    [ThreeSeatCase("Plague Belcher", 3, Each, "Walking Corpse", false, 1)]
    [ThreeSeatCase("Poison-Tip Archer", 3, Each, "Grizzly Bears", false, 1)]
    [ThreeSeatCase("Reckless Fireweaver", 1, Each, "Sol Ring", true, 1)]
    [ThreeSeatCase("Sabotender", 2, Each, "Forest", true, 1)]
    [ThreeSeatCase("Slash, Reptile Rampager", 1, Each, "Grizzly Bears", true, 2)]
    [ThreeSeatCase("Spitfire Lagac", 1, Each, "Forest", true, 1)]
    [ThreeSeatCase("Tunneling Geopede", 1, Each, "Forest", true, 1)]
    [ThreeSeatCase("Vela the Night-Clad", 3, Each, "Grizzly Bears", false, 1)]
    [ThreeSeatCase("Vengeful Dead", 1, Each, "Walking Corpse", false, 1)]
    [ThreeSeatCase("Wicked Visitor", 1, Each, "Glorious Anthem", false, 1)]
    [ThreeSeatCase("Weftstalker Ardent", 1, Each, "Memnite", true, 1)]
    [ThreeSeatCase("Witty Roastmaster", 1, Each, "Grizzly Bears", true, 1)]
    public async Task AWatchedEvent_ReachesBothOpponents(string card, string other, bool enters, int lost)
    {
        _game.Place(Alice, card);
        if (enters) _game.Enter(Alice, other);
        else _game.Leave(_game.Place(Alice, other), ZoneType.Graveyard);
        await _game.ResolveAsync();

        BothOpponentsAreAt(20 - lost);
        Alice.LifeTotal.Should().Be(20);
    }

    [Theory]
    [ThreeSeatCase("Elderfang Venom", 2, Each, "Llanowar Elves", false, 1, 1)]
    [ThreeSeatCase("Kalastria Healer", 1, Each, "Kazandu Blademaster", true, 1, 1)]
    [ThreeSeatCase("Kheru Bloodsucker", 1, Each, "Serra Angel", false, 2, 2)]
    [ThreeSeatCase("Locthwain Lancer", 2, Each, "Youthful Knight", false, 1, 0)]
    [ThreeSeatCase("Pactdoll Terror", 1, Each, "Sol Ring", true, 1, 1)]
    [ThreeSeatCase("Wayward Servant", 1, Each, "Walking Corpse", true, 1, 1)]
    [ThreeSeatCase("Wispdrinker Vampire", 2, Each, "Grizzly Bears", true, 1, 1)]
    public async Task AWatchedEvent_DrainsBothOpponents(string card, string other, bool enters, int lost, int gained)
    {
        GiveLibrary(Alice, 1);
        _game.Place(Alice, card);
        // The Ally can decline its separate entry counter and still trigger the Healer.
        if (other == "Kazandu Blademaster") _game.Script(Alice).QueueYesNo(false);
        if (enters) _game.Enter(Alice, other);
        else _game.Leave(_game.Place(Alice, other), ZoneType.Graveyard);
        await _game.ResolveAsync();

        BothOpponentsAreAt(20 - lost);
        Alice.LifeTotal.Should().Be(20 + gained);
    }

    [Fact]
    [ThreeSeatProof("Nadier's Nightblade", 1, Each)]
    public async Task NadiersNightblade_WhenATokenLeaves_EachOpponentLosesOne()
    {
        _game.Place(Alice, "Nadier's Nightblade");
        var alarm = _game.Place(Alice, "Raise the Alarm", ZoneType.Hand);
        _game.AddMana(Alice, "WW");
        (await _game.CastAsync(Alice, alarm)).Should().BeTrue();
        await _game.ResolveAsync();

        await BoltAsync(Alice.Zones.Battlefield.GetCards().OfType<Permanent>().First(c => c.IsToken));

        BothOpponentsAreAt(19);
        Alice.LifeTotal.Should().Be(21);
    }

    // ── Whenever a creature you control enters ──────────────────────────

    [Theory]
    [ThreeSeatCase("Corpse Knight", 1, Each, "Grizzly Bears")]
    [ThreeSeatCase("Impact Tremors", 1, Each, "Grizzly Bears")]
    [ThreeSeatCase("Warleader's Call", 2, Each, "Grizzly Bears")]
    [ThreeSeatCase("Glaring Fleshraker", 2, Each, "Memnite")]
    public async Task WhenACreatureYouControlEnters_EachOpponentLosesOne(string card, string creature)
    {
        _game.Place(Alice, card);
        _game.Enter(Alice, creature);

        await _game.ResolveAsync();

        BothOpponentsAreAt(19);
        Alice.LifeTotal.Should().Be(20);
    }

    // ── Whenever you cast a spell ───────────────────────────────────────

    [Theory]
    [ThreeSeatCase("Black Waltz No. 3", 2, Each, 2)]
    [ThreeSeatCase("Coruscation Mage", 2, Each, 1)]
    [ThreeSeatCase("Electrostatic Field", 2, Each, 1)]
    [ThreeSeatCase("Erebor Flamesmith", 1, Each, 1)]
    [ThreeSeatCase("Firebrand Archer", 1, Each, 1)]
    [ThreeSeatCase("Guttersnipe", 1, Each, 2)]
    [ThreeSeatCase("Kessig Flamebreather", 1, Each, 1)]
    public async Task WhenYouCastASpell_EachOpponentIsDealtDamage(string card, int damage)
    {
        _game.Place(Alice, card);
        var bears = _game.Place(Alice, "Grizzly Bears");

        await BoltAsync(bears);

        BothOpponentsAreAt(20 - damage);
        Alice.LifeTotal.Should().Be(20);
    }

    [Theory]
    [ThreeSeatCase("Bontu's Monument", 2, Each, "Grizzly Bears", "1G", 19, 21)]
    [ThreeSeatCase("Cabal Paladin", 1, Each, "Ornithopter", "", 18, 20)]
    public async Task WhenYouCastAPermanentSpell_EachOpponentLosesLife(string card, string cast, string mana,
        int theirs, int yours)
    {
        _game.Place(Alice, card);
        // Cabal Paladin's spell is historic (CR 700.6): an artifact one.
        var spell = _game.Place(Alice, cast, ZoneType.Hand);
        _game.AddMana(Alice, mana);
        (await _game.CastAsync(Alice, spell)).Should().BeTrue();

        await _game.ResolveAsync();

        BothOpponentsAreAt(theirs);
        Alice.LifeTotal.Should().Be(yours);
    }

    // CR 707.10, 800.1: the copy half of "cast or copy" is the trigger product's; the cast half reaches every opponent.
    [Fact]
    [ThreeSeatProof("Witherbloom Apprentice", 1, Each)]
    public async Task WitherbloomApprentice_WhenYouCastAnInstant_EachOpponentLosesOne()
    {
        _game.Place(Alice, "Witherbloom Apprentice");

        await BoltAsync(_game.Place(Alice, "Grizzly Bears"));

        BothOpponentsAreAt(19);
        Alice.LifeTotal.Should().Be(21);
    }

    // CR 119.3, 603.2, 608.2h: the second trigger includes the life lost to the first one.
    [Fact]
    [ThreeSeatProof("Wound Reflection", 1, Each)]
    public async Task WoundReflectionCountsEachOpponentsLossSeparately()
    {
        await _game.EnterAsync(Alice, "Wound Reflection");
        await _game.EnterAsync(Alice, "Wound Reflection");
        _game.SetTurn(Alice);
        using (_game.Game.EnterScope())
        {
            Fx.LoseLife(Alice, 3);
            Fx.LoseLife(Bob, 2);
            Fx.GainLife(Bob, 1);
            Fx.LoseLife(Carol, 4);
        }

        var changes = _game.Record<LifeChangedEvent>();
        await _game.BeginStepAsync(StepStateType.End);

        Alice.LifeTotal.Should().Be(17);
        Bob.LifeTotal.Should().Be(13);
        Carol.LifeTotal.Should().Be(4);
        changes.Select(change => change.Player).Should().BeEquivalentTo(new[] { Bob, Carol, Bob, Carol });
    }

    // ── Whenever a player draws ─────────────────────────────────────────

    // CR 121.2, 603.2: one trigger for each card an opponent draws, at either of them.
    [Theory]
    [InlineData("Underworld Dreams")]
    [InlineData("Fate Unraveler")]
    [ThreeSeatProof("Underworld Dreams", 1, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Fate Unraveler", 1, OpponentWordings.AnOpponent)]
    public async Task AnOpponentsDraw_DamagesThatOpponent(string card)
    {
        _game.Place(Alice, card);

        await DrawAsync(Carol, 2);
        await DrawAsync(Alice, 1);

        Carol.LifeTotal.Should().Be(18);
        Bob.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(20);

        await DrawAsync(Bob, 1);

        Bob.LifeTotal.Should().Be(19);
    }

    [Fact]
    [ThreeSeatProof("Psychosis Crawler", 2, Each)]
    public async Task PsychosisCrawler_EachOpponentLosesOneForYourDraw()
    {
        _game.Place(Alice, "Island", ZoneType.Hand);
        _game.Place(Alice, "Psychosis Crawler");

        await DrawAsync(Alice, 1);

        BothOpponentsAreAt(19);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Gixian Puppeteer", 1, Each)]
    public async Task GixianPuppeteer_EachOpponentLosesTwoForTheSecondDraw()
    {
        _game.Place(Alice, "Gixian Puppeteer");

        await DrawAsync(Alice, 2);

        BothOpponentsAreAt(18);
        Alice.LifeTotal.Should().Be(22);
    }

    [Fact]
    [ThreeSeatProof("Ro Laren, Double Agent", 1, Each)]
    public async Task RoLaren_DealsTwoToEachOpponentForTheSecondDraw()
    {
        _game.Place(Alice, "Ro Laren, Double Agent");

        await DrawAsync(Alice, 2);

        BothOpponentsAreAt(18);
        Alice.LifeTotal.Should().Be(20);
    }

    private async Task DrawAsync(Player player, int count)
    {
        GiveLibrary(player, count);
        using (_game.Game.EnterScope()) Fx.DrawCardsForTests(player, count);
        await _game.ResolveAsync();
    }

    // ── Whenever a creature you control dies ────────────────────────────

    [Theory]
    [ThreeSeatCase("Bastion of Remembrance", 2, Each, 1)]
    [ThreeSeatCase("Cauldron of Essence", 1, Each, 1)]
    [ThreeSeatCase("Cruel Celebrant", 1, Each, 1)]
    [ThreeSeatCase("The Meathook Massacre", 2, Each, 0)]
    [ThreeSeatCase("Vindictive Vampire", 1, Each, 1)]
    [ThreeSeatCase("Zulaport Cutthroat", 1, Each, 1)]
    public async Task WhenACreatureYouControlDies_EachOpponentLosesOne(string card, int gained)
    {
        _game.Place(Alice, card);
        var bears = _game.Place(Alice, "Grizzly Bears");

        await BoltAsync(bears);

        bears.Zone.Should().Be(ZoneType.Graveyard);
        BothOpponentsAreAt(19);
        Alice.LifeTotal.Should().Be(20 + gained);
    }

    [Fact]
    [ThreeSeatProof("Heartfire Hero", 2, Each)]
    public async Task HeartfireHero_WhenItDies_DealsItsPowerToEachOpponent()
    {
        var hero = _game.Place(Alice, "Heartfire Hero");

        // Valiant puts a +1/+1 counter on it as the Bolt targets it: it dies a 2/2.
        await BoltAsync(hero);

        hero.Zone.Should().Be(ZoneType.Graveyard);
        BothOpponentsAreAt(18);
    }

    // ── Whenever you gain life ──────────────────────────────────────────

    [Theory]
    [ThreeSeatCase("Cliffhaven Vampire", 2, Each)]
    [ThreeSeatCase("Epicure of Blood", 1, Each)]
    [ThreeSeatCase("Marauding Blight-Priest", 1, Each)]
    [ThreeSeatCase("Starscape Cleric", 4, Each)]
    public async Task WhenYouGainLife_EachOpponentLosesOne(string card)
    {
        _game.Place(Alice, card);
        _game.Enter(Alice, "Lone Missionary"); // you gain 4 life

        await _game.ResolveAsync();

        Alice.LifeTotal.Should().Be(24);
        BothOpponentsAreAt(19);
    }

    // ── Spells ──────────────────────────────────────────────────────────

    [Theory]
    [ThreeSeatCase("Breath of Malfegor", 1, Each, "3BR", 5, 0)]
    [ThreeSeatCase("Boltwave", 1, Each, "R", 3, 0)]
    [ThreeSeatCase("Sizzle", 1, Each, "2R", 3, 0)]
    [ThreeSeatCase("Zof Consumption // Zof Bloodbog", 1, Each, "4BB", 4, 4)]
    public async Task ASpell_HitsEachOpponent(string card, string mana, int lost, int gained)
    {
        var spell = _game.Place(Alice, card, ZoneType.Hand);
        _game.AddMana(Alice, mana);

        (await _game.CastAsync(Alice, spell)).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsAreAt(20 - lost);
        Alice.LifeTotal.Should().Be(20 + gained);
    }

    [Fact]
    [ThreeSeatProof("Ruinous Rampage", 1, Each, 1)]
    public async Task RampagesDamageModeHitsBothOpponents()
    {
        var spell = _game.Place(Alice, "Ruinous Rampage", ZoneType.Hand);
        _game.AddMana(Alice, "1RR");
        _game.Script(Alice).QueueMode(0);

        (await _game.CastAsync(Alice, spell)).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsAreAt(17);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Exsanguinate", 1, Each)]
    public async Task Exsanguinate_EachOpponentLosesX_AndYouGainAllOfIt()
    {
        var spell = _game.Place(Alice, "Exsanguinate", ZoneType.Hand);
        _game.AddMana(Alice, "BBBBB");
        _game.Script(Alice).QueueX(3);

        (await _game.CastAsync(Alice, spell)).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsAreAt(17);
        Alice.LifeTotal.Should().Be(26, "the life lost this way is Bob's and Carol's");
    }

    [Fact]
    [ThreeSeatProof("Creeping Chill", 2, Each)]
    public async Task CreepingChill_MilledFromYourLibrary_HitsEachOpponent()
    {
        var chill = _game.Place(Alice, "Creeping Chill", ZoneType.Library);
        GiveLibrary(Alice, 3);
        _game.Script(Alice).QueueYesNo(true);
        _game.Enter(Alice, "Stitcher's Supplier"); // mill three cards

        await _game.ResolveAsync();

        chill.Zone.Should().Be(ZoneType.Exile);
        BothOpponentsAreAt(17);
        Alice.LifeTotal.Should().Be(23);
    }

    // ── Each opponent sacrifices ────────────────────────────────────────

    /// <summary>Each seat controls one <paramref name="permanent"/>; Bob's and
    /// Carol's are sacrificed, Alice's is not.</summary>
    private async Task EachOpponentSacrificesAsync(string card, string mana, int? mode, string permanent)
    {
        var mine = _game.Place(Alice, permanent);
        var bobs = _game.Place(Bob, permanent);
        var carols = _game.Place(Carol, permanent);
        var spell = _game.Place(Alice, card, ZoneType.Hand);
        _game.AddMana(Alice, mana);
        if (mode is { } m) _game.Script(Alice).QueueMode(m);

        (await _game.CastAsync(Alice, spell)).Should().BeTrue();
        await _game.ResolveAsync();

        bobs.Zone.Should().Be(ZoneType.Graveyard);
        carols.Zone.Should().Be(ZoneType.Graveyard, "Carol is an opponent too (CR 102.3)");
        mine.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [ThreeSeatCase("Pick Your Poison", 1, Each, "G", 0, "Memnite", ModeArgument = 1)]
    [ThreeSeatCase("Pick Your Poison", 1, Each, "G", 1, "Impact Tremors", ModeArgument = 1)]
    [ThreeSeatCase("Pick Your Poison", 1, Each, "G", 2, "Storm Crow", ModeArgument = 1)]
    [ThreeSeatCase("Sheoldred's Edict", 1, Each, "1B", 0, "Grizzly Bears", ModeArgument = 1)]
    [ThreeSeatCase("Sheoldred's Edict", 1, Each, "1B", 2, "Chandra, Torch of Defiance", ModeArgument = 1)]
    public Task AModalEdict_EachOpponentSacrifices(string card, string mana, int mode, string permanent) =>
        EachOpponentSacrificesAsync(card, mana, mode, permanent);

    [Theory]
    [ThreeSeatCase("Mire in Misery", 1, Each, "1B", "Glorious Anthem")]
    [ThreeSeatCase("Tribute to the Wild", 1, Each, "1G", "Mind Stone")]
    [ThreeSeatCase("Yawning Fissure", 1, Each, "4R", "Forest")]
    public Task ASacrificeSpell_EachOpponentSacrifices(string card, string mana, string permanent) =>
        EachOpponentSacrificesAsync(card, mana, null, permanent);

    // ── Activated abilities ─────────────────────────────────────────────

    [Theory]
    [ThreeSeatCase("Archers' Parapet", 2, Each, "1B", 1)]
    [ThreeSeatCase("Bhaal's Invoker", 1, Each, "8", 4)]
    [ThreeSeatCase("Engine Rat", 2, Each, "5B", 2)]
    [ThreeSeatCase("Legion Guildmage", 1, Each, "5R", 3)]
    [ThreeSeatCase("Nettle Drone", 2, Each, "", 1)]
    [ThreeSeatCase("Panicked Altisaur", 2, Each, "", 2)]
    [ThreeSeatCase("Sauron, the Lidless Eye", 2, Each, "1BR", 2)]
    [ThreeSeatCase("Shivan Gorge", 2, Each, "2R", 1)]
    [ThreeSeatCase("Thermo-Alchemist", 2, Each, "", 1)]
    [ThreeSeatCase("Welder Automaton", 1, Each, "3R", 1)]
    public async Task AnActivatedAbility_HitsEachOpponent(string card, string mana, int lost)
    {
        var source = _game.Place(Alice, card);
        if (mana.Length > 0) _game.AddMana(Alice, mana);

        (await _game.ActivateAsync(Alice, Activated(source))).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsAreAt(20 - lost);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Merciless Enforcers", 2, Each)]
    public async Task EnforcersLifelinkGainsLifeForBothDamageRecipients()
    {
        var source = _game.Place(Alice, "Merciless Enforcers");
        _game.AddMana(Alice, "3B");
        (await _game.ActivateAsync(Alice, Activated(source))).Should().BeTrue();
        await _game.ResolveAsync();
        BothOpponentsAreAt(19);
        Alice.LifeTotal.Should().Be(22);
    }

    [Theory]
    [ThreeSeatCase("Crackling Perimeter", 1, Each, 1, "Boros Guildgate")]
    [ThreeSeatCase("Siege Zombie", 1, Each, 1, "Grizzly Bears", "Grizzly Bears", "Grizzly Bears")]
    [ThreeSeatCase("Sunshot Militia", 1, Each, 1, "Ornithopter", "Grizzly Bears")]
    public async Task TappingPermanentsPaysForTheInstructionAgainstBothOpponents(string card, int lost, params string[] payment)
    {
        var source = _game.Place(Alice, card);
        var tapped = payment.Select(name => (Permanent)_game.Place(Alice, name)).ToArray();
        foreach (var permanent in tapped.Where(permanent => permanent.IsTapped)) permanent.Untap();
        _game.SetTurn(Alice);
        _game.Script(Alice).QueueChoice(_ => tapped);

        (await _game.ActivateAsync(Alice, Activated(source))).Should().BeTrue();
        tapped.Should().OnlyContain(permanent => permanent.IsTapped);
        await _game.ResolveAsync();
        BothOpponentsAreAt(20 - lost);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Embraal Gear-Smasher", 1, Each)]
    public async Task SacrificingAnArtifactDamagesBothOpponents()
    {
        var source = _game.Place(Alice, "Embraal Gear-Smasher");
        var artifact = _game.Place(Alice, "Ornithopter");
        _game.Script(Alice).QueueChoice(_ => [artifact]);
        (await _game.ActivateAsync(Alice, Activated(source))).Should().BeTrue();
        artifact.Zone.Should().Be(ZoneType.Graveyard);
        await _game.ResolveAsync();
        BothOpponentsAreAt(18);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Diregraf Captain", 3, OpponentWordings.TargetOpponent)]
    public async Task LosingAnotherZombieDrainsTheChosenOpponent()
    {
        _game.Place(Alice, "Diregraf Captain");
        var zombie = _game.Place(Alice, "Walking Corpse");
        _game.Script(Alice).QueueTargets([Carol]);
        _game.Leave(zombie, ZoneType.Graveyard);
        await _game.ResolveAsync();

        Carol.LifeTotal.Should().Be(19);
        Bob.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Pierce Strider", 1, OpponentWordings.TargetOpponent)]
    public async Task StriderDrainsTheChosenOpponentOnEntry()
    {
        var strider = _game.Place(Alice, "Pierce Strider", ZoneType.Hand);
        _game.AddMana(Alice, "4");
        _game.Script(Alice).QueueTargets([Carol]);
        (await _game.CastAsync(Alice, strider)).Should().BeTrue();
        await _game.ResolveAsync();

        Carol.LifeTotal.Should().Be(17);
        Bob.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Dubious Delicacy", 4, OpponentWordings.TargetOpponent)]
    public async Task SacrificingTheDelicacyDrainsTheChosenOpponent()
    {
        var artifact = _game.Place(Alice, "Dubious Delicacy");
        _game.AddMana(Alice, "2");
        var drain = artifact.Abilities.OfType<IActivatedAbility>().Last();
        (await _game.ActivateAsync(Alice, drain, Carol)).Should().BeTrue();
        artifact.Zone.Should().Be(ZoneType.Graveyard);
        await _game.ResolveAsync();

        Carol.LifeTotal.Should().Be(17);
        Bob.LifeTotal.Should().Be(20);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Hazoret the Fervent", 3, Each)]
    public async Task Hazoret_DiscardACard_DealsTwoToEachOpponent()
    {
        var hazoret = _game.Place(Alice, "Hazoret the Fervent");
        _game.Place(Alice, "Island", ZoneType.Hand);
        _game.AddMana(Alice, "2R");

        (await _game.ActivateAsync(Alice, Activated(hazoret))).Should().BeTrue();
        await _game.ResolveAsync();

        Alice.Zones.Hand.Count.Should().Be(0);
        BothOpponentsAreAt(18);
    }

    [Fact]
    [ThreeSeatProof("Glint-Horn Buccaneer", 2, Each)]
    public async Task GlintHornBuccaneer_WhenYouDiscard_DealsOneToEachOpponent()
    {
        _game.Place(Alice, "Glint-Horn Buccaneer");
        var hazoret = _game.Place(Alice, "Hazoret the Fervent");
        _game.Place(Alice, "Island", ZoneType.Hand);
        _game.AddMana(Alice, "2R");

        (await _game.ActivateAsync(Alice, Activated(hazoret))).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsAreAt(17, "Hazoret deals 2 and the discard makes the Buccaneer deal 1");
    }

    [Fact]
    [ThreeSeatProof("Ramunap Ruins", 3, Each)]
    public async Task RamunapRuins_SacrificeADesert_DealsTwoToEachOpponent()
    {
        var ruins = _game.Place(Alice, "Ramunap Ruins");
        _game.AddMana(Alice, "2RR");

        (await _game.ActivateAsync(Alice, Activated(ruins))).Should().BeTrue();
        await _game.ResolveAsync();

        ruins.Zone.Should().Be(ZoneType.Graveyard);
        BothOpponentsAreAt(18);
    }

    [Fact]
    [ThreeSeatProof("Bolas's Citadel", 3, Each)]
    public async Task BolassCitadel_SacrificeTenNonlandPermanents_EachOpponentLosesTen()
    {
        var citadel = _game.Place(Alice, "Bolas's Citadel");
        for (var i = 0; i < 10; i++) _game.Place(Alice, "Memnite");

        (await _game.ActivateAsync(Alice, Activated(citadel))).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsAreAt(10);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Soul-Guide Lantern", 2, Each)]
    public async Task SoulGuideLantern_ExilesEachOpponentsGraveyard()
    {
        var lantern = _game.Place(Alice, "Soul-Guide Lantern");
        var mine = _game.Place(Alice, "Grizzly Bears", ZoneType.Graveyard);
        var bobs = _game.Place(Bob, "Grizzly Bears", ZoneType.Graveyard);
        var carols = _game.Place(Carol, "Grizzly Bears", ZoneType.Graveyard);

        (await _game.ActivateAsync(Alice, Activated(lantern))).Should().BeTrue();
        await _game.ResolveAsync();

        bobs.Zone.Should().Be(ZoneType.Exile);
        carols.Zone.Should().Be(ZoneType.Exile);
        mine.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ThreeSeatProof("Grove of the Burnwillows", 2, Each)]
    public async Task GroveOfTheBurnwillows_TappedForColour_EachOpponentGainsOne()
    {
        var grove = _game.Place(Alice, "Grove of the Burnwillows");
        var red = grove.Abilities.OfType<ManaAbility>().First(a => a.ManaGenerated.Red == 1);

        await _game.ActAsync(Alice, new PriorityAction.ActivateManaAbility(grove, red));
        await _game.ResolveAsync();

        BothOpponentsAreAt(21);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Wick, the Whorled Mind", 2, Each)]
    public async Task Wick_SacrificeASnail_DealsItsPowerToEachOpponent()
    {
        var wick = _game.Place(Alice, "Wick, the Whorled Mind");
        _game.Enter(Alice, "Burglar Rat"); // a Rat enters: Wick makes a 1/1 Snail
        await _game.ResolveAsync();
        GiveLibrary(Alice, 2);
        _game.AddMana(Alice, "UBR");

        (await _game.ActivateAsync(Alice, Activated(wick))).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsAreAt(19);
        Alice.LifeTotal.Should().Be(20);
    }

    // ── Planeswalkers ───────────────────────────────────────────────────

    [Fact]
    [ThreeSeatProof("Chandra, Torch of Defiance", 1, Each)]
    public async Task Chandra_IfYouDoNotCastTheCard_DealsTwoToEachOpponent()
    {
        var chandra = _game.Place(Alice, "Chandra, Torch of Defiance");
        _game.Place(Alice, "Island", ZoneType.Library); // a land can't be cast
        var exile = chandra.Abilities.OfType<LoyaltyAbility>().First(a => a.LoyaltyChange == 1);

        await _game.ActAsync(Alice, new PriorityAction.ActivateLoyaltyAbility(exile, []));
        await _game.ResolveAsync();

        BothOpponentsAreAt(18);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Grist, the Hunger Tide", 4, Each)]
    public async Task Grist_EachOpponentLosesLifeForYourCreatureCards()
    {
        _game.Place(Alice, "Grizzly Bears", ZoneType.Graveyard);
        _game.Place(Alice, "Grizzly Bears", ZoneType.Graveyard);
        var grist = (Planeswalker)_game.Place(Alice, "Grist, the Hunger Tide");
        using (_game.Game.EnterScope())
            Majik.Core.Services.CountersService.Add(grist, Majik.Core.Counters.CounterType.Loyalty, 3, replacements: null);

        await LoyaltyAsync(grist, -5);

        BothOpponentsAreAt(18);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Kaito, Bane of Nightmares", 4, Each)]
    public async Task Kaito_DrawsACardForEachOpponentWhoLostLifeThisTurn()
    {
        var kaito = _game.Place(Alice, "Kaito, Bane of Nightmares");
        GiveLibrary(Alice, 6);
        _game.Enter(Alice, "Cauldron Familiar"); // each opponent loses 1 life
        await _game.ResolveAsync();

        await LoyaltyAsync(kaito, 0);

        Alice.Zones.Hand.Count.Should().Be(2, "Bob and Carol each lost life this turn");
    }

    // ── At the beginning of each opponent's upkeep ──────────────────────

    private async Task UpkeepOfAsync(Player player, int turn)
    {
        _game.SetTurn(player, StepStateType.Untap, turn);
        await _game.BeginStepAsync(StepStateType.Upkeep);
    }

    [Fact]
    [ThreeSeatProof("Sheoldred, Whispering One", 3, Each)]
    public async Task Sheoldred_AtEachOpponentsUpkeep_ThatPlayerSacrifices()
    {
        _game.Place(Alice, "Sheoldred, Whispering One");
        var mine = _game.Place(Alice, "Grizzly Bears");
        var bobs = _game.Place(Bob, "Grizzly Bears");
        var carols = _game.Place(Carol, "Grizzly Bears");

        await UpkeepOfAsync(Bob, 2);

        bobs.Zone.Should().Be(ZoneType.Graveyard);
        carols.Zone.Should().Be(ZoneType.Battlefield, "it is Bob's upkeep");

        await UpkeepOfAsync(Carol, 3);

        carols.Zone.Should().Be(ZoneType.Graveyard, "Carol's upkeep is an opponent's upkeep too");
        mine.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ThreeSeatProof("Abhorrent Oculus", 3, Each)]
    public async Task AbhorrentOculus_ManifestsDreadAtEachOpponentsUpkeep()
    {
        _game.Place(Alice, "Abhorrent Oculus");
        GiveLibrary(Alice, 6);

        await UpkeepOfAsync(Bob, 2);
        Alice.Zones.Battlefield.Count.Should().Be(2, "Bob's upkeep");

        await UpkeepOfAsync(Carol, 3);
        Alice.Zones.Battlefield.Count.Should().Be(3, "Carol's upkeep is an opponent's upkeep too");

        await UpkeepOfAsync(Alice, 4);
        Alice.Zones.Battlefield.Count.Should().Be(3, "not at her own");
    }

    // ── Landfall and other triggers ─────────────────────────────────────

    [Fact]
    [ThreeSeatProof("Ruin Crab", 1, Each)]
    public async Task RuinCrab_Landfall_EachOpponentMillsThree()
    {
        _game.Place(Alice, "Ruin Crab");
        foreach (var player in _game.Players) GiveLibrary(player, 4);
        _game.Enter(Alice, "Island");

        await _game.ResolveAsync();

        Bob.Zones.Graveyard.Count.Should().Be(3);
        Carol.Zones.Graveyard.Count.Should().Be(3);
        Alice.Zones.Graveyard.Count.Should().Be(0);
    }

    [Fact]
    [ThreeSeatProof("Omnath, Locus of Creation", 2, Each)]
    public async Task Omnath_ThirdLandfall_DealsFourToEachOpponent()
    {
        _game.Place(Alice, "Omnath, Locus of Creation");
        for (var i = 0; i < 3; i++)
        {
            _game.Enter(Alice, "Island");
            await _game.ResolveAsync();
        }

        BothOpponentsAreAt(16);
        Alice.LifeTotal.Should().Be(24);
    }

    [Fact]
    [ThreeSeatProof("Klothys, God of Destiny", 3, Each)]
    public async Task Klothys_ExilingANonland_DealsTwoToEachOpponent()
    {
        _game.Place(Alice, "Klothys, God of Destiny");
        var bears = _game.Place(Bob, "Grizzly Bears", ZoneType.Graveyard);
        _game.Script(Alice).QueueTargets([bears]);
        _game.SetTurn(Alice, StepStateType.Draw);

        await _game.BeginStepAsync(StepStateType.PreCombatMain);

        bears.Zone.Should().Be(ZoneType.Exile);
        BothOpponentsAreAt(18);
        Alice.LifeTotal.Should().Be(22);
    }

    [Fact]
    [ThreeSeatProof("Lunar Convocation", 1, Each)]
    public async Task LunarConvocation_AtYourEndStep_IfYouGainedLife_EachOpponentLosesOne()
    {
        _game.Place(Alice, "Lunar Convocation");
        _game.Enter(Alice, "Lone Missionary");
        await _game.ResolveAsync();

        await _game.BeginStepAsync(StepStateType.End);

        Alice.LifeTotal.Should().Be(24);
        BothOpponentsAreAt(19);
    }

    [Fact]
    [ThreeSeatProof("Stormbreath Dragon", 3, Each)]
    public async Task StormbreathDragon_BecomingMonstrous_DealsEachOpponentTheirHandSize()
    {
        var dragon = _game.Place(Alice, "Stormbreath Dragon");
        _game.Place(Bob, "Island", ZoneType.Hand);
        for (var i = 0; i < 3; i++) _game.Place(Carol, "Island", ZoneType.Hand);
        _game.AddMana(Alice, "5RR");

        (await _game.ActivateAsync(Alice, Activated(dragon))).Should().BeTrue();
        await _game.ResolveAsync();

        Bob.LifeTotal.Should().Be(19);
        Carol.LifeTotal.Should().Be(17, "each opponent is dealt the number of cards in their own hand");
    }

    // ── Whenever this attacks ───────────────────────────────────────────

    [Fact]
    [ThreeSeatProof("Mardu Shadowspear", 1, Each)]
    public async Task MarduShadowspear_WhenItAttacks_EachOpponentLosesOne()
    {
        var spear = (Creature)_game.Place(Alice, "Mardu Shadowspear");
        spear.ClearSummoningSickness();
        foreach (var player in _game.Players) GiveLibrary(player, 2);
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(spear, Bob)]));

        await _game.RunTurnAsync(Alice);

        Carol.LifeTotal.Should().Be(19, "only Bob is attacked; the trigger still reaches Carol");
        Bob.LifeTotal.Should().Be(18, "the trigger and one combat damage");
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Sanguine Syphoner", 1, Each)]
    public async Task SanguineSyphoner_WhenItAttacks_EachOpponentLosesOne()
    {
        var syphoner = (Creature)_game.Place(Alice, "Sanguine Syphoner");
        foreach (var player in _game.Players) GiveLibrary(player, 2);
        var blocker = (Creature)_game.Place(Bob, "Hill Giant");
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(syphoner, Bob)]));
        _game.Script(Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, syphoner)]));

        await _game.RunTurnAsync(Alice);

        BothOpponentsAreAt(19, "only Bob is attacked; the trigger still reaches Carol");
        Alice.LifeTotal.Should().Be(21);
    }

    [Fact]
    [ThreeSeatProof("Graveyard Trespasser // Graveyard Glutton", 5, Each)]
    public async Task GraveyardGlutton_ForEachCreatureCardExiled_EachOpponentLosesOne()
    {
        var glutton = (Creature)_game.Place(Alice, "Graveyard Trespasser // Graveyard Glutton");
        using (_game.Game.EnterScope())
            Majik.Core.Keywords.DayboundNightbound.OnDayNightChanged([glutton], Majik.Core.Game.DayNightDesignation.Night);
        glutton.Name.Should().Be("Graveyard Glutton");
        _game.Place(Bob, "Grizzly Bears", ZoneType.Graveyard);
        _game.Place(Carol, "Grizzly Bears", ZoneType.Graveyard);
        foreach (var player in _game.Players) GiveLibrary(player, 2);
        var blocker = (Creature)_game.Place(Bob, "Wall of Omens");
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(glutton, Bob)]));
        _game.Script(Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, glutton)]));

        await _game.RunTurnAsync(Alice);

        BothOpponentsAreAt(18, "two creature cards were exiled");
        Alice.LifeTotal.Should().Be(22);
    }

    [Fact]
    [ThreeSeatProof("Sheoldred's Edict", 1, Each, 2)]
    public async Task SheoldredsEdict_EachOpponentSacrificesACreatureToken()
    {
        Card Token(Player p)
        {
            using var scope = _game.Game.EnterScope();
            return Majik.Core.Tokens.TokenFactory.CreateOnBattlefield(
                new Majik.Core.Tokens.TokenFactory.TokenSpec(1, 1, Named: "Spirit Token"), p, _game.Services.Zones);
        }
        var mine = Token(Alice);
        var bobs = Token(Bob);
        var carols = Token(Carol);
        var bobsBears = _game.Place(Bob, "Grizzly Bears");
        var spell = _game.Place(Alice, "Sheoldred's Edict", ZoneType.Hand);
        _game.AddMana(Alice, "1B");
        _game.Script(Alice).QueueMode(1);

        (await _game.CastAsync(Alice, spell)).Should().BeTrue();
        await _game.ResolveAsync();

        bobs.Zone.Should().NotBe(ZoneType.Battlefield);
        carols.Zone.Should().NotBe(ZoneType.Battlefield);
        mine.Zone.Should().Be(ZoneType.Battlefield);
        bobsBears.Zone.Should().Be(ZoneType.Battlefield, "it is not a token");
    }

    [Fact]
    [ThreeSeatProof("Bandit's Talent", 3, Each)]
    public async Task BanditsTalent_LevelTwo_AtEachOpponentsUpkeep_ThatPlayerLosesTwoWithOneOrFewerCards()
    {
        var talent = _game.Place(Alice, "Bandit's Talent");
        _game.AddMana(Alice, "B");
        (await _game.ActivateAsync(Alice, Activated(talent))).Should().BeTrue();
        await _game.ResolveAsync();

        await UpkeepOfAsync(Bob, 2);
        Bob.LifeTotal.Should().Be(18);
        Carol.LifeTotal.Should().Be(20, "it is Bob's upkeep");

        await UpkeepOfAsync(Carol, 3);
        Carol.LifeTotal.Should().Be(18, "Carol's upkeep is an opponent's upkeep too");

        await UpkeepOfAsync(Alice, 4);
        Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ThreeSeatProof("Bandit's Talent", 5, Each)]
    public async Task BanditsTalent_LevelThree_DrawsACardForEachOpponentWithOneOrFewerCards()
    {
        var talent = _game.Place(Alice, "Bandit's Talent");
        GiveLibrary(Alice, 5);
        _game.AddMana(Alice, "B");
        (await _game.ActivateAsync(Alice, Activated(talent))).Should().BeTrue();
        await _game.ResolveAsync();
        _game.AddMana(Alice, "3B");
        var levelThree = talent.Abilities.OfType<IActivatedAbility>().Where(a => a is not IManaAbility).Last();
        (await _game.ActivateAsync(Alice, levelThree)).Should().BeTrue();
        await _game.ResolveAsync();

        _game.SetTurn(Alice, StepStateType.Upkeep, 4);
        await _game.BeginStepAsync(StepStateType.Draw);

        Alice.Zones.Hand.Count.Should().Be(2, "Bob and Carol each hold one or fewer cards");
    }

    [Fact]
    [ThreeSeatProof("Ajani, Nacatl Pariah // Ajani, Nacatl Avenger", 5, Each)]
    public async Task AjaniNacatlAvenger_EachOpponentKeepsOneOfEachTypeAndSacrificesTheRest()
    {
        var ajani = _game.Enter(Alice, "Ajani, Nacatl Pariah // Ajani, Nacatl Avenger");
        await _game.ResolveAsync();
        var cat = Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.IsToken);
        _game.Script(Alice).QueueYesNo(true);
        await BoltAsync(cat); // a Cat dies: Ajani is exiled and returns transformed
        var avenger = Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == "Ajani, Nacatl Avenger");
        using (_game.Game.EnterScope())
            Majik.Core.Services.CountersService.Add(avenger, Majik.Core.Counters.CounterType.Loyalty, 1, replacements: null);
        var mine = new[] { _game.Place(Alice, "Grizzly Bears"), _game.Place(Alice, "Grizzly Bears") };
        var bobs = new[] { _game.Place(Bob, "Grizzly Bears"), _game.Place(Bob, "Grizzly Bears") };
        var carols = new[] { _game.Place(Carol, "Grizzly Bears"), _game.Place(Carol, "Grizzly Bears") };

        await LoyaltyAsync(avenger, -4);

        bobs.Count(c => c.Zone == ZoneType.Battlefield).Should().Be(1);
        carols.Count(c => c.Zone == ZoneType.Battlefield).Should().Be(1, "Carol is an opponent too (CR 102.3)");
        mine.Count(c => c.Zone == ZoneType.Battlefield).Should().Be(2);
    }

    // ── CR 800.4a: a player who has left the game is not an opponent ────

    [Theory]
    [InlineData("Cauldron Familiar", "enters", "")]
    [InlineData("Voldaren Epicure", "enters", "")]
    [InlineData("Corpse Knight", "creature enters", "")]
    [InlineData("Impact Tremors", "creature enters", "")]
    [InlineData("Warleader's Call", "creature enters", "")]
    [InlineData("Coruscation Mage", "cast", "")]
    [InlineData("Electrostatic Field", "cast", "")]
    [InlineData("Firebrand Archer", "cast", "")]
    [InlineData("Guttersnipe", "cast", "")]
    [InlineData("Kessig Flamebreather", "cast", "")]
    [InlineData("Bastion of Remembrance", "dies", "")]
    [InlineData("Cauldron of Essence", "dies", "")]
    [InlineData("Cruel Celebrant", "dies", "")]
    [InlineData("The Meathook Massacre", "dies", "")]
    [InlineData("Vindictive Vampire", "dies", "")]
    [InlineData("Zulaport Cutthroat", "dies", "")]
    [InlineData("Boltwave", "spell", "R")]
    [InlineData("Sizzle", "spell", "2R")]
    [InlineData("Zof Consumption // Zof Bloodbog", "spell", "4BB")]
    [InlineData("Archers' Parapet", "activated", "1B")]
    [InlineData("Engine Rat", "activated", "5B")]
    [InlineData("Nettle Drone", "activated", "")]
    [InlineData("Thermo-Alchemist", "activated", "")]
    public async Task AnOpponentWhoHasLeft_IsNotOneOfEachOpponent(string card, string template, string mana)
    {
        Bob.MarkLost();
        if (mana.Length > 0) _game.AddMana(Alice, mana);
        switch (template)
        {
            case "enters":
                _game.Enter(Alice, card);
                break;
            case "creature enters":
                _game.Place(Alice, card);
                _game.Enter(Alice, "Grizzly Bears");
                break;
            case "cast" or "dies":
                _game.Place(Alice, card);
                await BoltAsync(_game.Place(Alice, "Grizzly Bears"));
                break;
            case "spell":
                (await _game.CastAsync(Alice, _game.Place(Alice, card, ZoneType.Hand))).Should().BeTrue();
                break;
            case "activated":
                (await _game.ActivateAsync(Alice, Activated(_game.Place(Alice, card)))).Should().BeTrue();
                break;
        }

        await _game.ResolveAsync();

        Bob.LifeTotal.Should().Be(20, "Bob has left the game");
        Carol.LifeTotal.Should().BeLessThan(20);
    }

    [Fact]
    public async Task Exsanguinate_CountsOnlyTheLifeOfOpponentsStillInTheGame()
    {
        Bob.MarkLost();
        var spell = _game.Place(Alice, "Exsanguinate", ZoneType.Hand);
        _game.AddMana(Alice, "BBBBB");
        _game.Script(Alice).QueueX(3);

        (await _game.CastAsync(Alice, spell)).Should().BeTrue();
        await _game.ResolveAsync();

        Bob.LifeTotal.Should().Be(20, "Bob has left the game");
        Carol.LifeTotal.Should().Be(17);
        Alice.LifeTotal.Should().Be(23, "only Carol's life was lost this way");
    }

    // "Whenever you attack": the declaration is announced (CR 508.1m; #3953).

    [Fact]
    [ThreeSeatProof("Adeline, Resplendent Cathar", 3, Each)]
    public async Task Adeline_WhenYouAttack_MakesAHumanAttackingEachOpponent()
    {
        var adeline = (Creature)_game.Place(Alice, "Adeline, Resplendent Cathar");
        foreach (var player in _game.Players) GiveLibrary(player, 2);
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(adeline, Bob)]));

        await _game.RunTurnAsync(Alice);

        Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Human Token").Should().Be(2, "one for each opponent");
        Carol.LifeTotal.Should().Be(19, "the second Human attacks Carol");
    }

    [Fact]
    [ThreeSeatProof("Soaring Thought-Thief", 4, Each)]
    public async Task SoaringThoughtThief_WhenRoguesAttack_EachOpponentMillsTwo()
    {
        var thief = (Creature)_game.Place(Alice, "Soaring Thought-Thief");
        foreach (var player in _game.Players) GiveLibrary(player, 4);
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(thief, Bob)]));

        await _game.RunTurnAsync(Alice);

        Alice.Zones.Graveyard.Count.Should().Be(0);
        Bob.Zones.Graveyard.Count.Should().Be(2);
        Carol.Zones.Graveyard.Count.Should().Be(2);
    }

    /// <summary>Alice attacks Bob with an exerted Resolute Survivors and Bob's
    /// Wall of Omens blocks it, so no combat damage reaches a player: the only
    /// damage to a player is the trigger's 1 to each opponent (CR 806.1, 603.2,
    /// 701.43a), once to Bob and once to Carol, and Alice gains 1 once.</summary>
    [Fact]
    [ThreeSeatProof("Resolute Survivors", 2, Each)]
    public async Task ResoluteSurvivors_WheneverYouExertACreature_DealsOneToBothOpponents_AndYouGainOne()
    {
        var survivors = (Creature)_game.Place(Alice, "Resolute Survivors");
        var wall = (Creature)_game.Place(Bob, "Wall of Omens");
        foreach (var player in _game.Players) GiveLibrary(player, 2);
        var damage = _game.Record<DamageDealtEvent>();
        var life = _game.Record<LifeChangedEvent>();
        _game.Script(Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(survivors, Bob)]));
        _game.Script(Alice).QueueYesNo(true);
        _game.Script(Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(wall, survivors)]));

        await _game.RunTurnAsync(Alice);

        damage.Where(e => e.TargetPlayer is not null).Select(e => (e.DamageType, e.SourceCard, e.TargetPlayer, e.Amount)).Should().BeEquivalentTo(
                [(DamageType.Ability, (ICard?)survivors, (Player?)Bob, 1), (DamageType.Ability, (ICard?)survivors, (Player?)Carol, 1)],
                "the only damage to a player: 1 from the creature to each opponent, none in combat");
        BothOpponentsAreAt(19, "1 damage from the trigger, none from combat: Bob's Wall of Omens blocked (3 unblocked would leave him at 16)");
        Alice.LifeTotal.Should().Be(21, "she gains 1 life, once");
        life.Where(e => e.Player == Alice).Select(e => e.NewLife - e.PreviousLife).Should().Equal([1]);
        survivors.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    [ThreeSeatProof("Alchemist's Talent", 5, Each)]
    public async Task AlchemistsTalent_ASpellPaidWithTreasureManaDamagesBothOpponents()
    {
        var talent = (Permanent)await _game.EnterAsync(Alice, "Alchemist's Talent");
        await _game.ResolveAsync();
        foreach (var (bar, mana) in new[] { ("{1}{R}: Level 2", "1R"), ("{4}{R}: Level 3", "4R") })
        {
            _game.SetTurn(Alice);
            _game.AddMana(Alice, mana);
            (await _game.ActivateAsync(Alice, talent.Abilities.OfType<ActivatedAbility>().Single(a => a.Label == bar)))
                .Should().BeTrue();
            await _game.ResolveAsync();
        }
        var treasure = (Permanent)Majik.Core.Tokens.TokenFactory.CreateTreasure(Alice, _game.Services.Zones);
        var mana2 = treasure.Abilities.OfType<IManaAbility>().First(a => a.ManaGenerated.Green == 2);
        (await _game.ActAsync(Alice, new PriorityAction.ActivateManaAbility(treasure, mana2))).Should().BeTrue();

        (await _game.CastAsync(Alice, _game.Place(Alice, "Grizzly Bears", ZoneType.Hand))).Should().BeTrue();
        await _game.ResolveAsync();

        BothOpponentsAreAt(18, "the spell's mana value is 2");
        Alice.LifeTotal.Should().Be(20);
    }
}
