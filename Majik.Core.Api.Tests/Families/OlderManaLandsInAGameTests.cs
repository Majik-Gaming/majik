using FluentAssertions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The corners of the mana cards that had hand-written factories, as the shared abilities play them: what limited
/// mana is refused, what a price refuses, and when a condition or a count is read.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("refusals, shared energy, payment preference and when a condition or count is read")]
public sealed class OlderManaLandsInAGameTests
{
    // CR 106.6: "Spend this mana only to cast artifact spells."
    [Fact]
    public async Task MishrasWorkshop_ItsManaCastsNoCreature()
    {
        using var game = new TestGame();
        var workshop = (Permanent)game.Place(game.Alice, "Mishra's Workshop");
        var courser = game.Place(game.Alice, "Centaur Courser", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        await Tap(game, workshop, "CCC");

        (await game.CastAsync(game.Alice, courser)).Should().BeFalse();

        courser.Zone.Should().Be(ZoneType.Hand);
        game.Alice.ManaPool.Units.Count(unit => unit.Restriction != null).Should().Be(3);
    }

    // CR 105.2c, 106.6: Nest Invader is a green Eldrazi, so it is no colorless Eldrazi spell.
    [Fact]
    public async Task EldraziTemple_ItsManaCastsNoColoredEldrazi()
    {
        using var game = new TestGame();
        var temple = (Permanent)game.Place(game.Alice, "Eldrazi Temple");
        var invader = game.Place(game.Alice, "Nest Invader", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        await Tap(game, temple, "CC");

        (await game.CastAsync(game.Alice, invader)).Should().BeFalse();

        invader.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 702.73a, 106.6: Skeletal Changeling is every creature type and black, so no colorless Eldrazi either.
    [Fact]
    public async Task EldraziTemple_ItsManaPaysNoAbilityOfAColoredEldrazi()
    {
        using var game = new TestGame();
        var temple = (Permanent)game.Place(game.Alice, "Eldrazi Temple");
        var changeling = (Permanent)game.Place(game.Alice, "Skeletal Changeling");
        var regenerate = changeling.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(game.Alice, "B");
        await Tap(game, temple, "CC");

        (await game.ActivateAsync(game.Alice, regenerate)).Should().BeFalse();

        game.AddMana(game.Alice, "C");
        (await game.ActivateAsync(game.Alice, regenerate)).Should().BeTrue("other mana pays it");
    }

    // CR 602.5b: the threshold is a restriction on activating, so it is not read again as the ability resolves.
    [Fact]
    public async Task BarbarianRing_DealsItsDamageWhenTheGraveyardEmptiesAfterActivation()
    {
        using var game = new TestGame();
        var ring = (Permanent)game.Place(game.Alice, "Barbarian Ring");
        var fillers = Enumerable.Range(0, 7)
            .Select(_ => game.Place(game.Alice, "Mountain", ZoneType.Graveyard)).ToList();
        game.AddMana(game.Alice, "R");
        game.Script(game.Alice).QueueTargets(new object[] { game.Bob });
        (await game.ActivateAsync(game.Alice, ring.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        foreach (var card in fillers) game.Services.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Exile);
        game.Alice.Zones.Graveyard.GetCards().Should().ContainSingle("only the Ring is left there");

        await game.ResolveAsync();

        game.Bob.LifeTotal.Should().Be(18);
    }

    // CR 701.21a: "Sacrifice a Desert" offers no other land.
    [Fact]
    public async Task RamunapRuins_OnlyDesertsPayTheSacrifice()
    {
        using var game = new TestGame();
        var ruins = (Permanent)game.Place(game.Alice, "Ramunap Ruins");
        var desert = game.Place(game.Alice, "Desert");
        var mountain = game.Place(game.Alice, "Mountain");
        game.AddMana(game.Alice, "RRCC");
        List<string> offered = [];
        game.Script(game.Alice).QueueChoice(candidates =>
        {
            offered = [.. candidates.OfType<ICard>().Select(c => c.Name)];
            return [candidates.OfType<ICard>().First(c => c.Name == "Desert")];
        });

        (await game.ActivateAsync(game.Alice, ruins.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();

        offered.Should().BeEquivalentTo("Ramunap Ruins", "Desert");
        desert.Zone.Should().Be(ZoneType.Graveyard);
        mountain.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 107.14, 118.3: one energy counter pays for one of the two lands.
    [Fact]
    public async Task AetherHub_TwoOfThemShareTheirControllersEnergy()
    {
        using var game = new TestGame();
        var first = (Permanent)game.Place(game.Alice, "Aether Hub");
        var second = (Permanent)game.Place(game.Alice, "Aether Hub");
        game.Alice.GainEnergy(1);

        await Tap(game, first, "R");
        await Tap(game, second, "R");

        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("R")));
        (second.IsTapped, game.Alice.EnergyCounters).Should().Be((false, 0));
    }

    [Fact]
    public async Task MagusOfTheCoffers_WithNoSwampStillTakesItsPriceAndAddsNothing()
    {
        using var game = new TestGame();
        var magus = (Permanent)game.Place(game.Alice, "Magus of the Coffers");
        magus.ClearSummoningSickness();
        game.AddMana(game.Alice, "CC");

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(
            magus, magus.Abilities.OfType<ManaAbility>().Single()))).Should().BeTrue();

        (magus.IsTapped, game.Alice.ManaPool.IsEmpty).Should().Be((true, true));
    }

    // CR 302.6.
    [Fact]
    public async Task MagusOfTheCoffers_ThatJustArrivedCannotTap()
    {
        using var game = new TestGame();
        var magus = (Permanent)await game.EnterAsync(game.Alice, "Magus of the Coffers");
        game.Place(game.Alice, "Swamp");
        game.AddMana(game.Alice, "CC");

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(
            magus, magus.Abilities.OfType<ManaAbility>().Single()))).Should().BeFalse();

        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("CC")));
    }

    // CR 205.3i, 205.4: Watery Grave is a Swamp and no basic land; an opponent's Swamp is counted by neither.
    [Theory]
    [InlineData("Cabal Coffers", "CC", "BB")]
    [InlineData("Cabal Stronghold", "CCC", "B")]
    public async Task CabalLands_CountTheSwampsTheyName(string name, string price, string made)
    {
        using var game = new TestGame();
        var land = (Permanent)game.Place(game.Alice, name);
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Watery Grave");
        game.Place(game.Bob, "Swamp");
        game.AddMana(game.Alice, price);

        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(
            land, land.Abilities.OfType<ManaAbility>().Single(a => a.HasCountedTapOutput)))).Should().BeTrue();

        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(made)));
    }

    // CR 119.4, 120.3a: damage is no payment of life, so it may take the last life.
    [Fact]
    public async Task ElvesOfDeepShadow_MayBeTappedAtOneLife()
    {
        using var game = new TestGame();
        var elves = (Permanent)game.Place(game.Alice, "Elves of Deep Shadow");
        elves.ClearSummoningSickness();
        game.Alice.LoseLife(19);

        await Tap(game, elves, "B");

        (elves.IsTapped, game.Alice.LifeTotal).Should().Be((true, 0));
    }

    // A payment takes the free mana first, then energy, then life (CR 601.2g leaves the choice to the player).
    [Theory]
    [InlineData("Island", "Island", 1)]
    [InlineData("Mana Confluence", "Aether Hub", 0)]
    public async Task APayment_SpendsFreeManaBeforeEnergy_AndEnergyBeforeLife(string other, string tapped, int energyLeft)
    {
        using var game = new TestGame();
        var hub = (Permanent)game.Place(game.Alice, "Aether Hub");
        game.Alice.GainEnergy(1);
        var second = (Permanent)game.Place(game.Alice, other);
        var opt = game.Place(game.Alice, "Opt", ZoneType.Hand);

        (await game.CastAsync(game.Alice, opt)).Should().BeTrue();

        new[] { hub, second }.Where(land => land.IsTapped).Select(land => land.Name).Should().Equal(tapped);
        (game.Alice.EnergyCounters, game.Alice.LifeTotal).Should().Be((energyLeft, 20));
    }

    // CR 106.6: the limit belongs to the mana, so it stands after its source has left.
    [Theory]
    [InlineData("Juggernaut", true)]
    [InlineData("Hill Giant", false)]
    public async Task MishrasWorkshop_ItsManaKeepsItsLimitAfterTheLandLeft(string spell, bool castable)
    {
        using var game = new TestGame();
        var workshop = (Permanent)game.Place(game.Alice, "Mishra's Workshop");
        var card = game.Place(game.Alice, spell, ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        await Tap(game, workshop, "CCC");
        game.Leave(workshop, ZoneType.Exile);

        (await game.CastAsync(game.Alice, card)).Should().Be(castable);
    }

    // CR 708.4: a spell cast face down has no name, cost or artifact type.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task MishrasWorkshop_ItsManaCastsNoArtifactCreatureFaceDown(bool faceDown, bool castable)
    {
        using var game = new TestGame();
        var workshop = (Permanent)game.Place(game.Alice, "Mishra's Workshop");
        var wall = (Permanent)game.Place(game.Alice, "Steel Wall", ZoneType.Hand);
        wall.AddAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{0}")).CreateAbility(wall, game.Alice));
        await Tap(game, workshop, "CCC");

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(wall, [],
            AlternativeCost: faceDown ? FaceDownCastCost.Of(wall) : null))).Should().Be(castable);
    }

    // CR 105.3, 106.6: the source of the ability is asked for its colors as it is now.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task EldraziTemple_ItsManaPaysAnAbilityOnlyWhileItsSourceIsColorless(bool colored, bool paid)
    {
        using var game = new TestGame();
        var temple = (Permanent)game.Place(game.Alice, "Eldrazi Temple");
        var displacer = (Permanent)game.Place(game.Alice, "Eldrazi Displacer");
        var bear = game.Place(game.Bob, "Grizzly Bears");
        if (colored) game.Services.Effects.Register(ColorEffects.SetColors(displacer, Selector.Source, [ManaColor.Blue]));
        game.AddMana(game.Alice, "C");
        await Tap(game, temple, "CC");

        (await game.ActivateAsync(game.Alice, displacer.Abilities.OfType<ActivatedAbility>().Single(), bear)).Should().Be(paid);
    }

    // CR 106.6a, 701.6a: one of the four mana is enough, and the spell may still be the target.
    [Theory]
    [InlineData(true, ZoneType.Battlefield)]
    [InlineData(false, ZoneType.Graveyard)]
    public async Task DelightedHalfling_OneOfItsManaKeepsTheSpellFromBeingCountered(bool halflingPays, ZoneType ends)
    {
        using var game = new TestGame();
        var halfling = (Permanent)game.Place(game.Alice, "Delighted Halfling");
        halfling.ClearSummoningSickness();
        var jhoira = game.Place(game.Alice, "Jhoira, Weatherlight Captain", ZoneType.Hand);
        var counterspell = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Alice, halflingPays ? "CCR" : "CCRU");
        if (halflingPays) await Tap(game, halfling, "U");
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Alice, jhoira)).Should().BeTrue();

        (await game.CastAsync(game.Bob, counterspell, game.Services.Stack.Top!)).Should().BeTrue();
        await game.ResolveAsync();

        (jhoira.Zone, counterspell.Zone).Should().Be((ends, ZoneType.Graveyard));
    }

    // CR 602.5b: seven cards, before the land itself is put there as a cost.
    [Theory]
    [InlineData("Cabal Pit", "B", 20, 1)]
    [InlineData("Centaur Garden", "G", 20, 6)]
    [InlineData("Nomad Stadium", "W", 24, 3)]
    public async Task ThresholdLands_CountTheGraveyardBeforeTheirSacrifice(string name, string mana, int life, int power)
    {
        foreach (var cards in new[] { 6, 7 })
        {
            using var game = new TestGame();
            var land = (Permanent)game.Place(game.Alice, name);
            var giant = (Creature)game.Place(game.Alice, "Hill Giant");
            for (var i = 0; i < cards; i++) game.Place(game.Alice, "Mountain", ZoneType.Graveyard);
            game.AddMana(game.Alice, mana);
            var ability = land.Abilities.OfType<ActivatedAbility>().Single();

            (await game.ActivateAsync(game.Alice, ability, name == "Nomad Stadium" ? [] : [giant])).Should().Be(cards == 7);
            await game.ResolveAsync();

            (land.Zone, game.Alice.LifeTotal, giant.GetEffectivePower()).Should().Be(cards == 7
                ? (ZoneType.Graveyard, life, power) : (ZoneType.Battlefield, 20, 3));
        }
    }

    // CR 118.9, 106.6: mana that may not pay for the spell does not stop a way to cast it without mana.
    [Fact]
    public async Task LimitedManaInThePool_LeavesForceOfWillItsOtherPrice()
    {
        using var game = new TestGame();
        await Tap(game, (Permanent)game.Place(game.Alice, "Mishra's Workshop"), "CCC");
        game.AddMana(game.Alice, "UU");
        var force = game.Place(game.Alice, "Force of Will", ZoneType.Hand);
        var opt = game.Place(game.Alice, "Opt", ZoneType.Hand);
        var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, bolt, game.Alice)).Should().BeTrue();
        var context = game.Context();
        var pitch = CastOptions.Candidates(game.Alice, context)
            .Where(way => ReferenceEquals(way.Card, force) && way.Alternative is PrintedAlternativeCost)
            .Select(new OfferDryRun(context, game.Services.Effects).Offer).OfType<CastOption>().Single();

        (await game.CastAsync(game.Alice, force, game.Services.Stack.Top!)).Should().BeFalse("{3}{U}{U} with two blue mana");
        game.Script(game.Alice).QueueTargets([game.Services.Stack.Top!]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(force, [], AlternativeCost: pitch.Alternative)
            { PermissionOfferId = pitch.Id })).Should().BeTrue();
        await game.ResolveAsync();

        (game.Alice.LifeTotal, opt.Zone, bolt.Zone).Should().Be((19, ZoneType.Exile, ZoneType.Graveyard));
        game.Alice.ManaPool.Units.Should().HaveCount(5, "the other price takes no mana");
    }

    private static Task<bool> Tap(TestGame game, Permanent source, string output) =>
        game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(source, source.EffectiveAbilities
            .OfType<ManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse(output))));
}
