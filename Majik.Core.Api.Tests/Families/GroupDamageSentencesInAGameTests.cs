using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Damage to a whole group as one of several sentences (CR 608.2c): the sentence before it has happened when
/// the group is read, and the whole group is hit at once (CR 120.4).</summary>
[OwnCardRows("each row is a printed spell whose other sentence decides who is still there for the group")]
public sealed partial class GroupDamageSentencesInAGameTests
{
    private static TestGame Table(int seats) =>
        new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static Card Generated(TestGame game, string name, Player owner, ZoneType zone = ZoneType.Hand)
    {
        var result = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.Empty(result.Refusals);
        var card = Assert.IsType<GeneratedCard>(result.Card);
        return game.Place(owner, Assert.IsAssignableFrom<Card>(DefinitionBuild.Build(card.Definition, owner)), zone);
    }

    private static Permanent Fixture(TestGame game, Player owner, CardDefinitionBuilder card) =>
        (Permanent)game.Place(owner, DefinitionBuild.Build(card.Build(), owner));

    private static Permanent Sturdy(TestGame game, Player owner, string name = "Fixture Giant") =>
        Fixture(game, owner, CardDefinition.Creature(name, "", 1, 30));

    private static Permanent Walker(TestGame game, Player owner, string name = "Fixture Walker")
    {
        var walker = Fixture(game, owner, CardDefinition.Planeswalker(name, "", 30));
        if (walker.Counters.Count(CounterType.Loyalty) == 0) walker.Counters.Add(CounterType.Loyalty, 30);
        return walker;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StarOfExtinctionTakesTheLandFirstAndThenEveryCreatureAndPlaneswalker(int seats)
    {
        using var game = Table(seats);
        var star = Generated(game, "Star of Extinction", game.Alice);
        var land = (Permanent)game.Place(game.Bob, "Forest");
        var dual = Fixture(game, game.Bob,
            CardDefinition.Creature("Fixture Duelist", "", 1, 30).WithType(CardType.Planeswalker));
        dual.Counters.Add(CounterType.Loyalty, 30);
        var bystanders = game.Players.Select(player => Sturdy(game, player, "Fixture " + player.Name)).ToArray();
        var walkers = game.Players.Select(player => Walker(game, player, "Walker " + player.Name)).ToArray();
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRRRRRR");
        Assert.True(await game.CastAsync(game.Alice, star, land));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(1 + 2 * seats, hits.Count);
        Assert.All(hits, hit => Assert.Equal(20, hit.Amount));
        Assert.DoesNotContain(hits, hit => ReferenceEquals(hit.TargetCard, land) || hit.TargetPlayer is not null);
        Assert.All(bystanders, creature => Assert.Equal(20, creature.MarkedDamage));
        Assert.All(walkers, walker => Assert.Equal(10, walker.Counters.Count(CounterType.Loyalty)));
        Assert.Equal((20, 10), (dual.MarkedDamage, dual.Counters.Count(CounterType.Loyalty)));
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    /// <summary>CR 608.2b: the only target is gone, so nothing of the spell happens (Scorch the Fields ruling of
    /// 2011-01-22, Sagittars' Volley ruling of 2019-01-25).</summary>
    [Theory]
    [InlineData("Star of Extinction", "RRRRRRR", 2)]
    [InlineData("Star of Extinction", "RRRRRRR", 4)]
    [InlineData("Devastate", "RRRRR", 2)]
    [InlineData("Devastate", "RRRRR", 4)]
    [InlineData("Scorch the Fields", "RRRRR", 2)]
    [InlineData("Scorch the Fields", "RRRRR", 4)]
    [InlineData("Sagittars' Volley", "GGGG", 2)]
    [InlineData("Sagittars' Volley", "GGGG", 4)]
    public async Task AGoneTargetStopsTheDamageToo(string name, string mana, int seats)
    {
        using var game = Table(seats);
        var spell = Generated(game, name, game.Alice);
        var creature = Fixture(game, game.Bob, CardDefinition.Creature("Fixture Soldier", "", 1, 30).WithSubtype(CardSubtype.Human)
            .WithKeyword("Flying"));
        var target = name == "Sagittars' Volley"
            ? Fixture(game, game.Bob, CardDefinition.Creature("Fixture Victim", "", 1, 30).WithKeyword("Flying"))
            : game.Place(game.Bob, "Forest");
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        game.Leave(target, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Empty(hits);
        Assert.Equal(0, creature.MarkedDamage);
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    /// <summary>CR 702.12b, 608.2c: an indestructible land stays, and takes its share when it belongs to the group.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnIndestructibleAnimatedLandTakesTheStar(int seats)
    {
        using var game = Table(seats);
        var star = Generated(game, "Star of Extinction", game.Alice);
        var land = Fixture(game, game.Bob, CardDefinition.Creature("Fixture Arbor", "", 1, 30)
            .WithType(CardType.Land).WithKeyword("Indestructible"));
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRRRRRR");
        Assert.True(await game.CastAsync(game.Alice, star, land));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.Equal(20, land.MarkedDamage);
        Assert.Single(hits);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DevastateHitsEveryCreatureAndPlayerAfterTheLandIsGone(int seats)
    {
        using var game = Table(seats);
        var spell = Generated(game, "Devastate", game.Alice);
        var land = (Permanent)game.Place(game.Bob, "Forest");
        var creatures = game.Players.Select(player => Sturdy(game, player, "Fixture " + player.Name)).ToArray();
        var small = game.Place(game.Bob, "Llanowar Elves");
        var walker = Walker(game, game.Bob);
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRRRR");
        Assert.True(await game.CastAsync(game.Alice, spell, land));
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Graveyard, ZoneType.Graveyard), (land.Zone, small.Zone));
        Assert.Equal(1 + 2 * seats, hits.Count);
        Assert.All(creatures, creature => Assert.Equal(1, creature.MarkedDamage));
        Assert.All(game.Players, player => Assert.Equal(19, player.LifeTotal));
        Assert.Equal(30, walker.Counters.Count(CounterType.Loyalty));
    }

    /// <summary>Sagittars' Volley ruling of 2019-01-25: an indestructible creature that survives the first sentence
    /// takes the damage of the second.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task SagittarsVolleyHitsOnlyTheOpponentsFlyersThatAreLeft(int seats, bool indestructible)
    {
        using var game = Table(seats);
        var spell = Generated(game, "Sagittars' Volley", game.Alice);
        var own = Fixture(game, game.Alice, CardDefinition.Creature("Own Flyer", "", 1, 30).WithKeyword("Flying"));
        var ground = Sturdy(game, game.Bob);
        var victim = Fixture(game, game.Bob, indestructible
            ? CardDefinition.Creature("Fixture Victim", "", 1, 30).WithKeyword("Flying").WithKeyword("Indestructible")
            : CardDefinition.Creature("Fixture Victim", "", 1, 30).WithKeyword("Flying"));
        var others = game.Players.Skip(1)
            .Select(player => Fixture(game, player, CardDefinition.Creature("Flyer " + player.Name, "", 1, 30).WithKeyword("Flying")))
            .ToArray();
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "GGGG");
        Assert.True(await game.CastAsync(game.Alice, spell, victim));
        await game.ResolveAsync();

        Assert.Equal(indestructible ? ZoneType.Battlefield : ZoneType.Graveyard, victim.Zone);
        Assert.Equal(indestructible ? 1 : 0, victim.MarkedDamage);
        Assert.All(others, flyer => Assert.Equal(1, flyer.MarkedDamage));
        Assert.Equal((0, 0), (own.MarkedDamage, ground.MarkedDamage));
        Assert.Equal(others.Length + (indestructible ? 1 : 0), hits.Count);
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    /// <summary>Scorch the Fields ruling of 2011-01-22: it targets no Human and can be cast with none there.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScorchTheFieldsDestroysTheLandWithNoHumanThere(int seats)
    {
        using var game = Table(seats);
        var spell = Generated(game, "Scorch the Fields", game.Alice);
        var land = (Permanent)game.Place(game.Bob, "Forest");
        var other = Sturdy(game, game.Bob);
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRRRR");
        Assert.True(await game.CastAsync(game.Alice, spell, land));
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Graveyard, 0), (land.Zone, other.MarkedDamage));
        Assert.Empty(hits);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScorchTheFieldsHitsOnlyHumansAfterTheLandIsGone(int seats)
    {
        using var game = Table(seats);
        var spell = Generated(game, "Scorch the Fields", game.Alice);
        var land = (Permanent)game.Place(game.Bob, "Forest");
        var humans = game.Players.Select(player => Fixture(game, player,
            CardDefinition.Creature("Soldier " + player.Name, "", 1, 30).WithSubtype(CardSubtype.Human))).ToArray();
        var other = Sturdy(game, game.Bob);
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRRRR");
        Assert.True(await game.CastAsync(game.Alice, spell, land));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.All(humans, human => Assert.Equal(1, human.MarkedDamage));
        Assert.Equal(0, other.MarkedDamage);
        Assert.Equal(seats, hits.Count);
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    /// <summary>No target: the damage is dealt, also with nobody hit, and scry or the token follows (CR 608.2c; Scouring
    /// Sands ruling of 2013-09-15, the actions happen in the order written).</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task ScouringSandsSparesItsCastersCreaturesAndThenScries(int seats, bool creatures)
    {
        using var game = Table(seats);
        var spell = Generated(game, "Scouring Sands", game.Alice);
        var top = game.Place(game.Alice, "Forest", ZoneType.Library);
        var own = Sturdy(game, game.Alice);
        var theirs = creatures
            ? game.Players.Skip(1).Select(player => Sturdy(game, player, "Fixture " + player.Name)).ToArray()
            : [];
        var hits = game.Record<DamageDealtEvent>();
        var looked = game.Record<KeywordActionEvent>();
        game.Services.EventBus.Subscribe<KeywordActionEvent>(_ => Assert.Equal(theirs.Length, hits.Count));

        game.AddMana(game.Alice, "RRR");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(theirs.Length, hits.Count);
        Assert.All(theirs, creature => Assert.Equal(1, creature.MarkedDamage));
        Assert.Equal(0, own.MarkedDamage);
        Assert.Single(looked, action => action.Action.Equals("Scry", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task VampiresVengeanceSparesVampiresAndThenMakesABloodToken(int seats, bool creatures)
    {
        using var game = Table(seats);
        var spell = Generated(game, "Vampires' Vengeance", game.Alice);
        var vampire = Fixture(game, game.Bob,
            CardDefinition.Creature("Fixture Vampire", "", 1, 30).WithSubtype(CardSubtype.Vampire));
        var others = creatures ? game.Players.Select(player => Sturdy(game, player, "Fixture " + player.Name)).ToArray() : [];
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRR");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(others.Length, hits.Count);
        Assert.All(others, creature => Assert.Equal(2, creature.MarkedDamage));
        Assert.Equal(0, vampire.MarkedDamage);
        Assert.Single(game.Alice.Zones.Battlefield.CardsView, card => card.Name == "Blood Token");
    }
}

public sealed partial class GroupDamageSentencesInAGameTests
{
    /// <summary>CR 603.3, 608.2c: the permanent is gone when the group is read; the Spacecraft is no creature yet.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ExtinguisherBattleshipDestroysFirstAndThenHitsEveryCreature(int seats)
    {
        using var game = Table(seats);
        var ship = Generated(game, "Extinguisher Battleship", game.Alice);
        var land = (Permanent)game.Place(game.Bob, "Forest");
        var rock = (Permanent)game.Place(game.Bob, "Sol Ring");
        var creatures = game.Players.Select(player => Sturdy(game, player, "Fixture " + player.Name)).ToArray();
        var walker = Walker(game, game.Bob);
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRRRRRRR");
        game.Script(game.Alice).QueueTargets([rock]);
        Assert.True(await game.CastAsync(game.Alice, ship));
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Graveyard, ZoneType.Battlefield), (rock.Zone, land.Zone));
        Assert.Equal(seats, hits.Count);
        Assert.All(creatures, creature => Assert.Equal(4, creature.MarkedDamage));
        Assert.Equal(30, walker.Counters.Count(CounterType.Loyalty));
        Assert.Equal(0, ((Permanent)ship).MarkedDamage);
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    /// <summary>Extinguisher Battleship ruling of 2025-07-25: with its target gone, no creature is dealt damage
    /// (CR 608.2b).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ExtinguisherBattleshipWithItsTargetGoneDealsNoDamage(int seats)
    {
        using var game = Table(seats);
        var ship = Generated(game, "Extinguisher Battleship", game.Alice);
        var rock = (Permanent)game.Place(game.Bob, "Sol Ring");
        var creature = Sturdy(game, game.Bob);
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRRRRRRR");
        Assert.True(await game.CastAsync(game.Alice, ship));
        // The ship resolves; its trigger is aimed at the rock, which then leaves before the trigger resolves.
        game.Script(game.Alice).QueueTargets([rock]);
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
        {
            if (Majik.Core.Stack.StackEntry.Unwrap(added.StackObject) is ITriggeredAbility)
                game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
                {
                    game.Leave(rock, ZoneType.Exile);
                    return PriorityAction.Pass;
                });
        });
        await game.ResolveAsync();

        Assert.Empty(hits);
        Assert.Equal((ZoneType.Exile, 0), (rock.Zone, creature.MarkedDamage));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SurtlandFrostpyreScriesAndThenHitsEveryCreature(int seats)
    {
        using var game = Table(seats);
        var pyre = (Permanent)Generated(game, "Surtland Frostpyre", game.Alice, ZoneType.Battlefield);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        var creatures = game.Players.Select(player => Sturdy(game, player, "Fixture " + player.Name)).ToArray();
        var walker = Walker(game, game.Bob);
        var hits = game.Record<DamageDealtEvent>();
        var looked = game.Record<KeywordActionEvent>();

        game.AddMana(game.Alice, "UURRR");
        Assert.True(await game.ActivateAsync(game.Alice,
            Assert.Single(pyre.Abilities.OfType<ActivatedAbility>(), ability => ability is not IManaAbility)));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, pyre.Zone);
        Assert.Equal(seats, hits.Count);
        Assert.All(hits, hit => Assert.Same(pyre, hit.SourceCard));
        Assert.All(creatures, creature => Assert.Equal(2, creature.MarkedDamage));
        Assert.Equal(30, walker.Counters.Count(CounterType.Loyalty));
        Assert.Single(looked, action => action.Action.Equals("Scry", StringComparison.OrdinalIgnoreCase));
    }
}
