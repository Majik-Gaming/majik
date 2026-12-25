using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class PrintedUncounterableInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates("Carnage Tyrant", 1)]
    public async Task CounterspellCanTargetTyrantButCannotCounterIt(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        var tyrant = game.Place(game.Alice, "Carnage Tyrant", ZoneType.Hand);
        var opponent = game.Players.Last();
        var counterspell = game.Place(opponent, "Counterspell", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();
        game.AddMana(game.Alice, "4GG");
        game.AddMana(opponent, "UU");

        (await game.CastAsync(game.Alice, tyrant)).Should().BeTrue();
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        (await game.CastAsync(opponent, counterspell, spell)).Should().BeTrue();
        opponent.ManaPool.Total.Should().Be(0);
        await game.ResolveAsync();

        resolved.Select(e => Assert.IsType<Spell>(e.StackObject).Card).Should().Equal(counterspell, tyrant);
        countered.Should().BeEmpty("CR 101.2 and 701.6a");
        tyrant.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates("Carnage Tyrant", 2)]
    public async Task TyrantTramplesAndHasHexproof(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        var opponent = game.Players.Last();
        var tyrant = (Permanent)game.Place(game.Alice, "Carnage Tyrant");
        var blocker = (Permanent)game.Place(opponent, "Grizzly Bears");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(tyrant, opponent)]));
        game.Script(opponent).QueueBlockers(new BlockPlan([new(blocker, tyrant)]));
        await game.RunTurnAsync(game.Alice);

        blocker.Zone.Should().Be(ZoneType.Graveyard);
        opponent.LifeTotal.Should().Be(15, "CR 702.19b: assign two to the blocker and five to the defending player");

        game.SetTurn(game.Alice);
        var opposingBounce = game.Place(opponent, "Unsummon", ZoneType.Hand);
        var ownBounce = game.Place(game.Alice, "Unsummon", ZoneType.Hand);
        game.AddMana(opponent, "U");
        game.AddMana(game.Alice, "U");
        (await game.CastAsync(opponent, opposingBounce)).Should().BeFalse("the only creature has hexproof (CR 702.11b)");
        (await game.CastAsync(game.Alice, ownBounce, tyrant)).Should().BeTrue();
        await game.ResolveAsync();
        tyrant.Zone.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Validates("Supreme Verdict", 1)]
    [Validates("Supreme Verdict", 2)]
    public async Task VerdictDestroysCreaturesThroughCounterspell(bool fourSeats)
    {
        using var game = AtSeats(fourSeats);
        var verdict = game.Place(game.Alice, "Supreme Verdict", ZoneType.Hand);
        verdict.Definition.Should().NotBeNull().And.BeSameAs(NamedCardFactory.DefinitionOf(verdict.Name));
        var opponent = game.Players.Last();
        var counterspell = game.Place(opponent, "Counterspell", ZoneType.Hand);
        var bears = game.Players.Select(player => game.Place(player, "Grizzly Bears")).ToArray();
        var hazard = game.Place(game.Alice, "Hazoret the Fervent");
        var land = game.Place(opponent, "Forest");
        var boa = (Permanent)game.Place(opponent, "River Boa");
        boa.AddRegenerationShield();
        game.AddMana(game.Alice, "1WWU");
        game.AddMana(opponent, "UU");
        var countered = game.Record<SpellCounteredEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();

        (await game.CastAsync(game.Alice, verdict)).Should().BeTrue();
        (await game.CastAsync(opponent, counterspell, Assert.IsType<Spell>(game.Services.Stack.Top))).Should().BeTrue();
        await game.ResolveAsync();

        resolved.Select(e => Assert.IsType<Spell>(e.StackObject).Card).Should().Equal(counterspell, verdict);
        countered.Should().BeEmpty();
        foreach (var bear in bears)
        {
            bear.Zone.Should().Be(ZoneType.Graveyard);
            var owner = bear.Owner!;
            owner.Zones.Graveyard.GetCards().Should().Contain(bear, "CR 701.8a");
            owner.Zones.Battlefield.GetCards().Should().NotContain(bear);
        }
        hazard.Zone.Should().Be(ZoneType.Battlefield, "CR 702.12b");
        land.Zone.Should().Be(ZoneType.Battlefield);
        boa.Zone.Should().Be(ZoneType.Battlefield, "CR 701.19a");
        boa.IsTapped.Should().BeTrue();
    }

    [Fact]
    public async Task ATransformingCardsProtectionBelongsToThePrintedFront()
    {
        const string name = "Howlpack Piper // Wildsong Howler";
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var counterspell = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Alice, "3G");
        game.AddMana(game.Bob, "UU");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        (await game.CastAsync(game.Bob, counterspell, Assert.IsType<Spell>(game.Services.Stack.Top))).Should().BeTrue();
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        card.Name.Should().Be("Howlpack Piper");
        card.Abilities.OfType<KeywordAbility>().Should().Contain(marker => KeywordMarkers.IsUncounterable(marker));
        game.Game.DayNight.BecomeNight();
        card.Name.Should().Be("Wildsong Howler");
        card.Abilities.OfType<KeywordAbility>().Should().NotContain(marker => KeywordMarkers.IsUncounterable(marker));
    }

    [Fact]
    public async Task AFaceDownCastDoesNotHaveItsPrintedCounterProtection()
    {
        using var game = new TestGame();
        var akroma = game.Game.CreateCard(game.Alice, "Akroma, Angel of Fury");
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        // Use the two printed bindings on a playable fixture, as in the face-down cast suite.
        var morph = Assert.Single(akroma.Abilities.OfType<FaceDownCastAbility>());
        var protection = Assert.Single(akroma.Abilities.OfType<KeywordAbility>(), KeywordMarkers.IsUncounterable);
        creature.AddAbility(morph.Definition.CreateAbility(creature, game.Alice));
        creature.AddAbility(new KeywordAbility(protection.Keyword, creature, game.Alice));
        var counterspell = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        game.AddMana(game.Alice, "3");
        game.AddMana(game.Bob, "UU");

        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(creature, [],
            AlternativeCost: FaceDownCastCost.Of(creature)))).Should().BeTrue();
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        (await game.CastAsync(game.Bob, counterspell, spell)).Should().BeTrue();
        await game.ResolveAsync();

        countered.Should().ContainSingle().Which.CounteredSpell.Should().BeSameAs(spell);
        creature.Zone.Should().Be(ZoneType.Graveyard, "a face-down spell has no abilities (CR 708.2a)");
    }

    [Theory]
    [InlineData("Supreme Verdict", true, false)]
    [InlineData("Day of Judgment", false, false)]
    [InlineData("Day of Judgment", false, true)]
    public async Task ASpellCopyKeepsItsPrintedProtectionWithoutInheritingTheOriginalsGrant(string name, bool printed, bool paid)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var counterspell = game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();
        if (paid)
        {
            var boseiju = (Permanent)game.Place(game.Alice, "Boseiju, Who Shelters All");
            var mana = boseiju.Abilities.OfType<ManaAbility>().Single();
            (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(boseiju, mana))).Should().BeTrue();
            game.Alice.LifeTotal.Should().Be(18);
        }
        else if (!printed)
            await ActivateMistriseVillage(game);
        game.AddMana(game.Alice, printed ? "1WWU" : paid ? "1WW" : "2WW");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        var stack = game.Services.Stack;
        var original = Assert.IsType<Spell>(stack.Top);
        original.CannotBeCountered.Should().BeTrue();
        SpellCopier.PushCopyOfTopSpell(stack, original, game.Bob);
        var copy = Assert.IsType<Spell>(stack.Top);
        copy.Controller.Should().Be(game.Bob);
        game.AddMana(game.Alice, "UU");
        (await game.CastAsync(game.Alice, counterspell, copy)).Should().BeTrue();
        await game.ResolveAsync();

        if (printed)
        {
            countered.Should().BeEmpty();
            resolved.Should().Contain(e => e.StackObject == copy, "copied printed ability (CR 707.10)");
            // Neither sweep has a creature to destroy. Only the two actual cards reach the graveyard (CR 707.10a).
            foreach (var player in game.Players) player.Zones.Battlefield.GetCards().Should().BeEmpty();
            game.Alice.Zones.Graveyard.GetCards().Should().HaveCount(2).And.Contain(new ICard[] { card, counterspell });
            game.Bob.Zones.Graveyard.GetCards().Should().BeEmpty();
        }
        else
        {
            countered.Should().ContainSingle().Which.CounteredSpell.Should().BeSameAs(copy);
            resolved.Should().NotContain(e => e.StackObject == copy, "the copy never received a cast-time grant");
        }
        resolved.Should().Contain(e => e.StackObject == original);
    }

    [Fact]
    public async Task TheNextSpellUsesUpMistriseVillagesGrantEvenWithPrintedProtection()
    {
        using var game = new TestGame();
        var tyrant = game.Place(game.Alice, "Carnage Tyrant", ZoneType.Hand);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var counterspell = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        var countered = game.Record<SpellCounteredEvent>();
        await ActivateMistriseVillage(game);
        game.AddMana(game.Alice, "5GGG");
        game.AddMana(game.Bob, "UU");

        (await game.CastAsync(game.Alice, tyrant)).Should().BeTrue();
        await game.ResolveAsync();
        (await game.CastAsync(game.Alice, bears)).Should().BeTrue();
        (await game.CastAsync(game.Bob, counterspell, Assert.IsType<Spell>(game.Services.Stack.Top))).Should().BeTrue();
        await game.ResolveAsync();

        tyrant.Zone.Should().Be(ZoneType.Battlefield);
        bears.Zone.Should().Be(ZoneType.Graveyard);
        countered.Should().ContainSingle().Which.CounteredSpell.Card.Should().BeSameAs(bears);
    }

    private static TestGame AtSeats(bool fourSeats) => new(alice: new(Deck: ["Forest"]),
        carol: fourSeats ? new() : null, dave: fourSeats ? new() : null);

    private static async Task ActivateMistriseVillage(TestGame game)
    {
        var village = game.Place(game.Alice, "Mistrise Village");
        var ability = village.Abilities.OfType<IActivatedAbility>().Single();
        game.AddMana(game.Alice, "U");
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();
    }
}
