using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// The parts of hand-built lines that their own games did not assert, each proved in a game.
/// </summary>
public sealed class HandBuiltLinesInAGameTests
{
    private static IActivatedAbility Ability(Card card, int index) =>
        card.Abilities.OfType<IActivatedAbility>().Where(a => a is not IManaAbility).ElementAt(index);

    [Fact]
    public async Task Relic_Tap_TheTargetPlayerChoosesWhichCardTheyExile()
    {
        using var t = new TestGame();
        var relic = t.Place(t.Alice, "Relic of Progenitus");
        var first = t.Place(t.Bob, "Memnite", ZoneType.Graveyard);
        var second = t.Place(t.Bob, "Hill Giant", ZoneType.Graveyard);
        t.Script(t.Bob).QueueFromPile(cards => cards.Single(c => c.Name == "Hill Giant"));

        (await t.ActivateAsync(t.Alice, Ability(relic, 0), t.Bob)).Should().BeTrue();
        await t.ResolveAsync();

        second.Zone.Should().Be(ZoneType.Exile, "the target player chooses the card");
        first.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task Relic_Sweep_ExilingItIsACost_AndItsNewControllerDraws()
    {
        using var t = new TestGame(alice: new(Deck: ["Wastes", "Wastes"]), bob: new(Deck: ["Wastes", "Wastes"]));
        var relic = t.Place(t.Alice, "Relic of Progenitus");
        relic.ChangeController(t.Bob);
        t.AddMana(t.Bob, "1");
        var hand = t.Bob.Zones.Hand.GetCards().Count();

        (await t.ActivateAsync(t.Bob, Ability(relic, 1))).Should().BeTrue();
        relic.Zone.Should().Be(ZoneType.Exile, "\"Exile this artifact\" is paid before the ability resolves");
        await t.ResolveAsync();

        t.Bob.Zones.Hand.GetCards().Count().Should().Be(hand + 1, "the ability's controller draws");
    }

    [Fact]
    public async Task StoneBrain_ExilingItIsACost()
    {
        using var t = new TestGame();
        var brain = t.Place(t.Alice, "The Stone Brain");
        t.AddMana(t.Alice, "2");
        t.Script(t.Alice).QueueCardName("Memnite");

        (await t.ActivateAsync(t.Alice, Ability(brain, 0), t.Bob)).Should().BeTrue();

        brain.Zone.Should().Be(ZoneType.Exile, "\"Exile The Stone Brain\" is paid before the ability resolves");
    }

    [Fact]
    public async Task Eidolon_TwoSpellsBeforeTheFirstTriggerResolves_EachIsPunished()
    {
        using var t = new TestGame();
        t.Place(t.Alice, "Eidolon of the Great Revel");
        var bolts = new[] { t.Place(t.Bob, "Lightning Bolt", ZoneType.Hand), t.Place(t.Bob, "Lightning Bolt", ZoneType.Hand) };
        t.AddMana(t.Bob, "RR");

        (await t.CastAsync(t.Bob, bolts[0], t.Alice)).Should().BeTrue();
        (await t.CastAsync(t.Bob, bolts[1], t.Alice)).Should().BeTrue();
        await t.ResolveAsync();

        t.Bob.LifeTotal.Should().Be(16);
    }

    [Fact]
    public async Task RoilingVortex_TwoFreeSpellsBeforeTheFirstTriggerResolves_EachIsPunished()
    {
        using var t = new TestGame();
        t.Place(t.Alice, "Roiling Vortex");
        var creatures = new[] { t.Place(t.Alice, "Memnite"), t.Place(t.Alice, "Memnite") };
        var pacts = new[] { t.Place(t.Bob, "Slaughter Pact", ZoneType.Hand), t.Place(t.Bob, "Slaughter Pact", ZoneType.Hand) };

        (await t.CastAsync(t.Bob, pacts[0], creatures[0])).Should().BeTrue();
        (await t.CastAsync(t.Bob, pacts[1], creatures[1])).Should().BeTrue();
        await t.ResolveAsync();

        t.Bob.LifeTotal.Should().Be(10);
    }

    [Fact]
    public async Task CynicalLoner_ItsNewControllerSearchesTheirOwnLibrary()
    {
        using var t = new TestGame(alice: new(Deck: ["Memnite"]), bob: new(Deck: ["Ornithopter"]));
        var loner = t.Place(t.Alice, "Cynical Loner");
        loner.ChangeController(t.Bob);
        ((Permanent)loner).Tap();
        t.SetTurn(t.Bob, StepStateType.PreCombatMain);
        t.Script(t.Bob).QueueYesNo(true);

        await t.BeginStepAsync(StepStateType.PostCombatMain);

        t.Bob.Zones.Graveyard.GetCards().Select(c => c.Name).Should().Equal("Ornithopter");
        t.Alice.Zones.Graveyard.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task Chalice_EachTriggerCountersItsOwnSpell()
    {
        using var t = new TestGame();
        var chalice = t.Place(t.Alice, "Chalice of the Void");
        ((Permanent)chalice).Counters.Add(CounterType.Charge, 1);
        var bolts = new[] { t.Place(t.Bob, "Lightning Bolt", ZoneType.Hand), t.Place(t.Bob, "Lightning Bolt", ZoneType.Hand) };
        t.AddMana(t.Bob, "RR");

        (await t.CastAsync(t.Bob, bolts[0], t.Alice)).Should().BeTrue();
        (await t.CastAsync(t.Bob, bolts[1], t.Alice)).Should().BeTrue();
        await t.ResolveAsync();

        t.Alice.LifeTotal.Should().Be(20, "both are countered");
        bolts.Should().OnlyContain(b => b.Zone == ZoneType.Graveyard);
    }

    [Fact]
    public async Task ExpeditionMap_RevealsTheFoundLand_AndSearchesItsNewControllersLibrary()
    {
        using var t = new TestGame(alice: new(Deck: ["Wastes"]), bob: new(Deck: ["Mountain"]));
        var map = t.Place(t.Alice, "Expedition Map");
        map.ChangeController(t.Bob);
        t.AddMana(t.Bob, "2");
        var revealed = t.Record<CardRevealedEvent>();

        (await t.ActivateAsync(t.Bob, Ability(map, 0))).Should().BeTrue();
        await t.ResolveAsync();

        t.Bob.Zones.Hand.GetCards().Select(c => c.Name).Should().Contain("Mountain", "\"your library\" is the controller's");
        revealed.Select(e => e.Card.Name).Should().Contain("Mountain", "\"reveal it\"");
        t.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task EyeOfUgin_SearchesItsNewControllersLibrary()
    {
        using var t = new TestGame(alice: new(Deck: ["Memnite"]), bob: new(Deck: ["Ornithopter"]));
        var eye = t.Place(t.Alice, "Eye of Ugin");
        eye.ChangeController(t.Bob);
        t.AddMana(t.Bob, "7");

        (await t.ActivateAsync(t.Bob, Ability(eye, 0))).Should().BeTrue();
        await t.ResolveAsync();

        t.Bob.Zones.Hand.GetCards().Select(c => c.Name).Should().Contain("Ornithopter");
        t.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task SneakAttack_PutsACreatureFromItsNewControllersHand()
    {
        using var t = new TestGame();
        var attack = t.Place(t.Alice, "Sneak Attack");
        attack.ChangeController(t.Bob);
        var mine = t.Place(t.Alice, "Memnite", ZoneType.Hand);
        var theirs = t.Place(t.Bob, "Hill Giant", ZoneType.Hand);
        t.AddMana(t.Bob, "R");
        t.Script(t.Alice).QueueYesNo(true);
        t.Script(t.Bob).QueueYesNo(true);

        (await t.ActivateAsync(t.Bob, Ability(attack, 0))).Should().BeTrue();
        await t.ResolveAsync();

        theirs.Zone.Should().Be(ZoneType.Battlefield);
        theirs.Controller.Should().BeSameAs(t.Bob);
        mine.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task UpTheBeanstalk_ItsNewControllerDraws_ForTheirOwnBigSpell()
    {
        using var t = new TestGame(alice: new(Deck: ["Wastes", "Wastes"]), bob: new(Deck: ["Wastes", "Wastes"]));
        var stalk = t.Place(t.Alice, "Up the Beanstalk");
        stalk.ChangeController(t.Bob);
        var spell = t.Place(t.Bob, "Craw Wurm", ZoneType.Hand);
        t.AddMana(t.Bob, "4GG");
        t.SetTurn(t.Bob);

        (await t.CastAsync(t.Bob, spell)).Should().BeTrue();
        await t.ResolveAsync();

        t.Bob.Zones.Hand.GetCards().Should().ContainSingle(c => c.Name == "Wastes", "its controller draws");
        t.Alice.Zones.Hand.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task TamiyosSafekeeping_ProtectsANoncreaturePermanent()
    {
        using var t = new TestGame();
        var land = t.Place(t.Alice, "Wastes");
        var spell = t.Place(t.Alice, "Tamiyo's Safekeeping", ZoneType.Hand);
        t.AddMana(t.Alice, "G");

        (await t.CastAsync(t.Alice, spell, land)).Should().BeTrue();
        await t.ResolveAsync();

        Majik.Core.Combat.CombatAbilities.HasIndestructible((Permanent)land).Should().BeTrue();
        t.Alice.LifeTotal.Should().Be(22);
    }

    [Fact]
    public void LeylineOfSanctity_HexproofFollowsItsController()
    {
        using var t = new TestGame();
        var leyline = t.Enter(t.Alice, "Leyline of Sanctity");
        t.Alice.HasHexproof.Should().BeTrue();

        leyline.ChangeController(t.Bob);

        t.Bob.HasHexproof.Should().BeTrue();
        t.Alice.HasHexproof.Should().BeFalse();
    }

    [Theory]
    [InlineData("Hill Giant", 17, 20)]
    [InlineData("Lightning Bolt", 20, 17)]
    public async Task DeflectingPalm_PreventsOnlyTheSourceItsCasterChose(string chosen, int alice, int bob)
    {
        using var t = new TestGame();
        t.Place(t.Bob, "Hill Giant");
        var bolt = t.Place(t.Bob, "Lightning Bolt", ZoneType.Hand);
        var palm = t.Place(t.Alice, "Deflecting Palm", ZoneType.Hand);
        t.AddMana(t.Bob, "R");
        t.AddMana(t.Alice, "RW");
        t.Script(t.Alice).QueueFromPile(cards => cards.Single(c => c.Name == chosen));

        (await t.CastAsync(t.Bob, bolt, t.Alice)).Should().BeTrue();
        (await t.CastAsync(t.Alice, palm)).Should().BeTrue();
        await t.ResolveAsync();

        t.Alice.LifeTotal.Should().Be(alice);
        t.Bob.LifeTotal.Should().Be(bob);
    }

    [Fact]
    public async Task StoneBrain_ItsControllerChoosesWhichCopiesAreExiled()
    {
        using var t = new TestGame(bob: new(Deck: ["Lightning Bolt", "Wastes"]));
        var brain = t.Place(t.Alice, "The Stone Brain");
        var graveyard = Enumerable.Range(0, 4).Select(_ => t.Place(t.Bob, "Lightning Bolt", ZoneType.Graveyard)).ToArray();
        var held = t.Place(t.Bob, "Lightning Bolt", ZoneType.Hand);
        t.AddMana(t.Alice, "2");
        t.Script(t.Alice).QueueCardName("Lightning Bolt");
        // The one in hand first, then three of the graveyard: the fifth and the library's stay.
        t.Script(t.Alice).QueueLibraryPick(cards => cards.Single(card => card == held));
        for (var i = 1; i < 4; i++)
        {
            var next = graveyard[i];
            t.Script(t.Alice).QueueLibraryPick(cards => cards.Single(card => card == next));
        }

        (await t.ActivateAsync(t.Alice, Ability(brain, 0), t.Bob)).Should().BeTrue();
        await t.ResolveAsync();

        held.Zone.Should().Be(ZoneType.Exile);
        graveyard.Count(c => c.Zone == ZoneType.Exile).Should().Be(3);
        graveyard[0].Zone.Should().Be(ZoneType.Graveyard, "it was not chosen");
    }

    [Fact]
    public async Task SojournersCompanion_OnTheBattlefield_HasNoActivatedAbility()
    {
        using var t = new TestGame();
        var companion = await t.EnterAsync(t.Alice, "Sojourner's Companion");

        companion.Abilities.OfType<IActivatedAbility>()
            .Where(a => Majik.Core.Abilities.ActivationZone.Of(a) == ZoneType.Battlefield).Should().BeEmpty();
    }

    [Fact]
    public async Task AnimateDead_LeavingTheBattlefield_TriggersItsSacrificeOnce()
    {
        using var t = new TestGame();
        var body = t.Place(t.Bob, "Hill Giant", ZoneType.Graveyard);
        var aura = t.Place(t.Alice, "Animate Dead", ZoneType.Hand);
        t.AddMana(t.Alice, "1B");
        (await t.CastAsync(t.Alice, aura, body)).Should().BeTrue();
        await t.ResolveAsync();
        body.Zone.Should().Be(ZoneType.Battlefield);
        var fired = t.Record<Majik.Core.Domain.DomainEvents.TriggeredAbilityTriggeredEvent>();

        t.Leave(aura, ZoneType.Graveyard);
        await t.ResolveAsync();

        fired.Should().ContainSingle();
        body.Zone.Should().Be(ZoneType.Graveyard);
    }
}
