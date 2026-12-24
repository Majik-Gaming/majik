using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Cards that were refused until a definition replaced their factory (Majik-Gaming/majik#7026), in the cases their
/// lines' own games do not meet: state-based actions, objects that leave together, a second controller, another player's
/// turn. Each at two and at four seats.</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class ReplacedCardsNewlyPlayableInAGameTests
{
    private static int Hand(Player player) => player.Zones.Hand.GetCards().Count();

    private static TestGame New(int seats)
    {
        using var scope = TestGame.AtLeastSeats(seats);
        string[] deck = [.. Enumerable.Repeat("Wastes", 12)];
        return new TestGame(alice: new(Deck: deck), bob: new(Deck: deck));
    }

    private static async Task Equip(TestGame game, Permanent equipment, Permanent creature)
    {
        game.AddMana(equipment.Controller!, "1");
        var equip = equipment.Abilities.OfType<EquipActivatedAbility>().Single();
        (await game.ActivateAsync(equipment.Controller!, equip, creature)).Should().BeTrue();
        await game.ResolveAsync();
    }

    private static async Task Cast(TestGame game, Player player, string name, string mana, params object[] targets)
    {
        var card = game.Place(player, name, ZoneType.Hand);
        game.AddMana(player, mana);
        (await game.CastAsync(player, card, targets)).Should().BeTrue(name);
        await game.ResolveAsync();
    }

    /// <summary>CR 704.5f, 603.10a: +1/-1 kills a creature with toughness 1, and Skullclamp looks back at it.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Skullclamp_KillsAOneToughnessCreature_AndDrawsTwo(int seats)
    {
        using var game = New(seats);
        await Cast(game, game.Alice, "Skullclamp", "1");
        var clamp = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == "Skullclamp");
        var elves = (Creature)game.Place(game.Alice, "Llanowar Elves");
        var courser = (Creature)game.Place(game.Alice, "Centaur Courser");

        await Equip(game, clamp, courser);
        (courser.GetEffectivePower(), courser.GetEffectiveToughness()).Should().Be((4, 2));
        await Equip(game, clamp, elves);
        await game.ResolveAsync();

        elves.Zone.Should().Be(ZoneType.Graveyard);
        (courser.GetEffectivePower(), courser.GetEffectiveToughness()).Should().Be((3, 3), "it moved to the Elves");
        clamp.AttachedTo.Should().BeNull();
        Hand(game.Alice).Should().Be(2);
        game.Players.Skip(1).Sum(Hand).Should().Be(0);
    }

    /// <summary>CR 603.10a: the Equipment and its creature die at one time, and it still sees it.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Skullclamp_DestroyedWithItsCreature_StillDraws(int seats)
    {
        using var game = New(seats);
        var clamp = (Permanent)game.Place(game.Alice, "Skullclamp");
        var courser = (Creature)game.Place(game.Alice, "Centaur Courser");
        game.Place(game.Alice, "Grizzly Bears"); // dies too, unequipped
        await Equip(game, clamp, courser);

        await Cast(game, game.Alice, "Akroma's Vengeance", "4WW");
        await game.ResolveAsync();

        clamp.Zone.Should().Be(ZoneType.Graveyard);
        courser.Zone.Should().Be(ZoneType.Graveyard);
        Hand(game.Alice).Should().Be(2, "once, for the equipped creature only");
    }

    /// <summary>CR 109.5, 603.3a: its controller draws, whoever controls the creature; exile is not dying (CR 700.4).</summary>
    [Theory]
    [InlineData(2, "Lightning Bolt", "R", 2)]
    [InlineData(4, "Lightning Bolt", "R", 2)]
    [InlineData(2, "Swords to Plowshares", "W", 0)]
    [InlineData(4, "Swords to Plowshares", "W", 0)]
    public async Task Skullclamp_OnACreatureAnOpponentGained_DrawsForItsController(int seats, string removal, string mana, int drawn)
    {
        using var game = New(seats);
        var clamp = (Permanent)game.Place(game.Alice, "Skullclamp");
        var bears = (Creature)game.Place(game.Alice, "Grizzly Bears");
        await Equip(game, clamp, bears);
        bears.SetController(game.Bob); // it stays attached (CR 301.5d)

        await Cast(game, game.Alice, removal, mana, bears);
        await game.ResolveAsync();

        bears.Zone.Should().Be(drawn > 0 ? ZoneType.Graveyard : ZoneType.Exile);
        Hand(game.Alice).Should().Be(drawn);
        Hand(game.Bob).Should().Be(0);
    }

    /// <summary>CR 702.12b, 704.5f, 704.5g: an indestructible artifact creature keeps lethal damage until the Forge
    /// leaves, and toughness 0 still puts it into the graveyard.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DarksteelForge_SavesArtifactCreaturesFromDamage_NotFromZeroToughness(int seats)
    {
        using var game = New(seats);
        await Cast(game, game.Alice, "Darksteel Forge", "9");
        var forge = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == "Darksteel Forge");
        var mine = (Creature)game.Place(game.Alice, "Ornithopter");
        var weakened = (Creature)game.Place(game.Alice, "Ornithopter");
        var bears = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Creature)game.Place(game.Bob, "Ornithopter");

        foreach (var creature in new[] { mine, bears, theirs })
            await Cast(game, game.Bob, "Lightning Bolt", "R", creature);
        mine.Zone.Should().Be(ZoneType.Battlefield);
        bears.Zone.Should().Be(ZoneType.Graveyard, "not an artifact");
        theirs.Zone.Should().Be(ZoneType.Graveyard, "another player's");

        await Cast(game, game.Bob, "Shatter", "1R", forge);
        forge.Zone.Should().Be(ZoneType.Battlefield, "the Forge is one of the artifacts you control");

        await Cast(game, game.Bob, "Last Gasp", "1B", weakened);
        weakened.Zone.Should().Be(ZoneType.Graveyard);

        game.Leave(forge, ZoneType.Exile);
        game.CheckStateBasedActions();
        mine.Zone.Should().Be(ZoneType.Graveyard, "the damage is still marked on it");
    }

    /// <summary>CR 111.4, 301.5: the token's name, colour and types, and the bonus the Equipment moves.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Glimmerlight_MakesItsToken_AndEquipsIt(int seats)
    {
        using var game = New(seats);
        await Cast(game, game.Alice, "Glimmerlight", "2");
        await game.ResolveAsync();

        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Single();
        token.Name.Should().Be("Glimmer Token");
        token.IsToken.Should().BeTrue();
        token.GetEffectiveColors().Should().BeEquivalentTo([ManaColor.White]);
        token.HasType(CardType.Enchantment).Should().BeTrue();
        token.GetEffectiveSubtypes().Should().BeEquivalentTo([CardSubtype.Glimmer]);
        game.Players.Skip(1).SelectMany(p => p.Zones.Battlefield.GetCards()).Should().BeEmpty();

        var light = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == "Glimmerlight");
        (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((1, 1));
        await Equip(game, light, token);
        (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((2, 2));
        game.Leave(light, ZoneType.Graveyard);
        (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((1, 1));
    }

    /// <summary>CR 702.8a, 303.4: cast on another player's turn onto that player's creature, and it goes when the creature does.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FranticStrength_AtInstantSpeed_OnAnyCreature_AndGoesWithIt(int seats)
    {
        using var game = New(seats);
        var bears = (Creature)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Bob, Majik.Core.StateMachine.StepStateType.BeginningOfCombat);

        await Cast(game, game.Alice, "Frantic Strength", "2G", bears);

        var aura = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == "Frantic Strength");
        aura.AttachedTo.Should().BeSameAs(bears);
        (bears.GetEffectivePower(), bears.GetEffectiveToughness()).Should().Be((4, 4));
        bears.HasEffectiveKeyword("Trample").Should().BeTrue();

        await Cast(game, game.Alice, "Murder", "1BB", bears);
        bears.Zone.Should().Be(ZoneType.Graveyard);
        aura.Zone.Should().Be(ZoneType.Graveyard, "CR 704.5m");
    }

    /// <summary>CR 603.10a: the enchantment leaves with the creatures and still sees each of yours die, and only yours.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BastionOfRemembrance_LeavingWithItsCreatures_DrainsEachOpponentForEach(int seats)
    {
        using var game = New(seats);
        await Cast(game, game.Alice, "Bastion of Remembrance", "2B");
        await game.ResolveAsync();
        game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Single().Name.Should().Be("Human Soldier Token");
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Grizzly Bears");

        await Cast(game, game.Alice, "Akroma's Vengeance", "4WW");
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(22);
        game.Players.Skip(1).Select(p => p.LifeTotal).Should().AllBeEquivalentTo(18);
    }

    /// <summary>CR 601.2f, 704.5f: creature spells cost {2} less and no coloured mana less, a 1/1 of yours dies, and another
    /// player's is untouched.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HeartlessSummoning_ReducesGenericOnly_AndShrinksOnlyYours(int seats)
    {
        using var game = New(seats);
        await Cast(game, game.Alice, "Heartless Summoning", "1B");
        var theirs = (Creature)game.Place(game.Bob, "Llanowar Elves");

        await Cast(game, game.Alice, "Llanowar Elves", "G");
        await Cast(game, game.Alice, "Centaur Courser", "G"); // {2}{G}

        var courser = game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Should().ContainSingle().Which;
        (courser.GetEffectivePower(), courser.GetEffectiveToughness()).Should().Be((2, 2));
        (theirs.GetEffectivePower(), theirs.GetEffectiveToughness()).Should().Be((1, 1));
    }
}
