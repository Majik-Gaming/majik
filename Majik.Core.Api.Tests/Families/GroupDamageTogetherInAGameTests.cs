using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// One sentence of damage to a group (CR 608.2f): a targeted player's creatures, two amounts in one sentence, and an
/// amount counted as the spell resolves (CR 608.2h). A permanent that both halves name is dealt the sum once.
/// </summary>
[OwnCardRows("each row is a printed sentence whose group, amount or player decides who is hit")]
public sealed partial class GroupDamageTogetherInAGameTests
{
    private static TestGame Table(int seats) =>
        new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static Permanent Fixture(TestGame game, Player owner, CardDefinitionBuilder card) =>
        (Permanent)game.Place(owner, DefinitionBuild.Build(card.Build(), owner));

    private static Permanent Creature(TestGame game, Player owner, string name, string cost = "", int toughness = 30,
        params string[] keywords)
    {
        var builder = CardDefinition.Creature(name, cost, 1, toughness);
        foreach (var keyword in keywords) builder = builder.WithKeyword(keyword);
        return Fixture(game, owner, builder);
    }

    private static Permanent Walker(TestGame game, Player owner, string name)
    {
        var walker = Fixture(game, owner, CardDefinition.Planeswalker(name, "", 30));
        if (walker.Counters.Count(CounterType.Loyalty) == 0) walker.Counters.Add(CounterType.Loyalty, 30);
        return walker;
    }

    private static Player Other(TestGame game, int seats) => seats == 4 ? game.Carol : game.Bob;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SimoonHitsOnlyTheCreaturesOfTheTargetedOpponent(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Simoon", ZoneType.Hand);
        var target = Other(game, seats);
        var theirs = new[]
        {
            Creature(game, target, "First"),
            Creature(game, target, "Warded", keywords: "Hexproof"),
        };
        var others = game.Players.Where(player => player != target)
            .Select(player => Creature(game, player, "Bystander " + player.Name)).ToArray();
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RG");
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        await game.ResolveAsync();

        Assert.All(theirs, creature => Assert.Equal(1, creature.MarkedDamage));
        Assert.All(others, creature => Assert.Equal(0, creature.MarkedDamage));
        Assert.Equal(2, hits.Count);
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KaerveksHexHitsAGreenCreatureOnceWithBothAmounts(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Kaervek's Hex", ZoneType.Hand);
        var green = Creature(game, game.Bob, "Green", "{G}");
        var blackGreen = Creature(game, game.Bob, "Rot", "{B}{G}");
        var red = Creature(game, game.Bob, "Red", "{R}");
        var black = Creature(game, game.Bob, "Black", "{B}");
        var own = Creature(game, game.Alice, "Own Green", "{G}");
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "BBBB");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal((2, 1, 1, 0, 2),
            (green.MarkedDamage, blackGreen.MarkedDamage, red.MarkedDamage, black.MarkedDamage, own.MarkedDamage));
        Assert.Equal(4, hits.Count);
        Assert.Equal(2, hits.Single(hit => ReferenceEquals(hit.TargetCard, green)).Amount);
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RadiatingLightningHitsThePlayerForThreeAndTheirCreaturesForOne(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Radiating Lightning", ZoneType.Hand);
        var target = Other(game, seats);
        var theirs = Creature(game, target, "Warded", keywords: "Hexproof");
        var others = game.Players.Where(player => player != target)
            .Select(player => Creature(game, player, "Bystander " + player.Name)).ToArray();
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRRR");
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        await game.ResolveAsync();

        Assert.Equal((17, 1), (target.LifeTotal, theirs.MarkedDamage));
        Assert.All(others, creature => Assert.Equal(0, creature.MarkedDamage));
        Assert.All(game.Players.Where(player => player != target), player => Assert.Equal(20, player.LifeTotal));
        Assert.Equal(2, hits.Count);
    }

    /// <summary>CR 608.2b: the only target is illegal, so the creatures are not dealt damage either.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RadiatingLightningDoesNothingWhenItsPlayerCannotBeTargeted(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Radiating Lightning", ZoneType.Hand);
        var theirs = Creature(game, game.Bob, "Theirs");
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRRR");
        Assert.True(await game.CastAsync(game.Alice, spell, game.Bob));
        Fixture(game, game.Bob, CardDefinition.Creature("Warden", "", 1, 30).WithKeyword("Hexproof"));
        game.Place(game.Bob, "Leyline of Sanctity");
        await game.ResolveAsync();

        Assert.Empty(hits);
        Assert.Equal((0, 20), (theirs.MarkedDamage, game.Bob.LifeTotal));
    }

    /// <summary>The planeswalker's controller names the group; a planeswalker that is also a creature takes both.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ChandrasFuryHitsThePlaneswalkerAndItsControllersCreatures(int seats, bool walking)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Chandra's Fury", ZoneType.Hand);
        var owner = Other(game, seats);
        var walker = Walker(game, owner, "Their Walker");
        if (walking)
        {
            walker = Fixture(game, owner, CardDefinition.Creature("Walking Walker", "", 1, 30).WithType(CardType.Planeswalker));
            walker.Counters.Add(CounterType.Loyalty, 30);
        }
        var theirs = Creature(game, owner, "Theirs");
        var own = Creature(game, game.Alice, "Own");
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRRRR");
        Assert.True(await game.CastAsync(game.Alice, spell, walker));
        await game.ResolveAsync();

        Assert.Equal(30 - (walking ? 5 : 4), walker.Counters.Count(CounterType.Loyalty));
        Assert.Equal((1, 0), (theirs.MarkedDamage, own.MarkedDamage));
        Assert.Equal(2, hits.Count);
        if (walking) Assert.Equal(5, hits.Single(hit => ReferenceEquals(hit.TargetCard, walker)).Amount);
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChandrasFuryAtAPlayerHitsTheirCreatures(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Chandra's Fury", ZoneType.Hand);
        var target = Other(game, seats);
        var theirs = Creature(game, target, "Theirs");
        var own = Creature(game, game.Alice, "Own");

        game.AddMana(game.Alice, "RRRRR");
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        await game.ResolveAsync();

        Assert.Equal((16, 1, 0), (target.LifeTotal, theirs.MarkedDamage, own.MarkedDamage));
    }

    /// <summary>Two targets: a creature that is both takes 3 at once, and one illegal target leaves the other half.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task SeismicWaveAddsTheHalvesAndKeepsTheLegalOne(int seats, bool gone)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Seismic Wave", ZoneType.Hand);
        var opponent = Other(game, seats);
        var both = Creature(game, opponent, "Both");
        var machine = Fixture(game, opponent, CardDefinition.Creature("Machine", "", 1, 30).WithType(CardType.Artifact));
        var other = Creature(game, opponent, "Other");
        var own = Creature(game, game.Alice, "Own");
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "RRR");
        Assert.True(await game.CastAsync(game.Alice, spell, both, opponent));
        if (gone) game.Leave(both, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal((gone ? 0 : 3, 0, 1, 0), (both.MarkedDamage, machine.MarkedDamage, other.MarkedDamage, own.MarkedDamage));
        Assert.Equal(gone ? 1 : 2, hits.Count);
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    public async Task BrigidHitsOnlyTheTargetedPlayersAttackersAndBlockers(int seats, bool fighting)
    {
        using var game = Table(seats);
        var brigid = (Permanent)game.Place(game.Alice, "Brigid, Hero of Kinsbaile", ZoneType.Battlefield);
        var blocker = Creature(game, game.Bob, "Blocker");
        var idle = Creature(game, game.Bob, "Idle");
        var attacker = Creature(game, game.Alice, "Attacker");
        var hits = game.Record<DamageDealtEvent>();
        game.SetTurn(game.Alice, Majik.Core.StateMachine.StepStateType.DeclareBlockers, turn: 3);
        if (fighting)
        {
            var combat = game.Game.BeginCombat(game.Alice);
            combat.DeclareAttackers([new(attacker, game.Bob)]);
            combat.DeclareBlockers([new(blocker, attacker)]);
        }

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(brigid.Abilities.OfType<IActivatedAbility>()), game.Bob));
        await game.ResolveAsync();

        Assert.Equal((0, 0), (idle.MarkedDamage, attacker.MarkedDamage));
        Assert.Equal(fighting ? 2 : 0, blocker.MarkedDamage);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    [InlineData(2, 3)]
    [InlineData(4, 3)]
    public async Task TropicalStormAddsOneForBlue(int seats, int x)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Tropical Storm", ZoneType.Hand);
        var blueFlyer = Creature(game, game.Bob, "Blue Flyer", "{U}", keywords: "Flying");
        var flyer = Creature(game, game.Bob, "Flyer", "{W}", keywords: "Flying");
        var blue = Creature(game, game.Bob, "Blue", "{U}");
        var ground = Creature(game, game.Bob, "Ground", "{G}");
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "GGGG");
        game.Script(game.Alice).QueueX(x);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal((x + 1, x, 1, 0), (blueFlyer.MarkedDamage, flyer.MarkedDamage, blue.MarkedDamage, ground.MarkedDamage));
        Assert.Equal(x == 0 ? 2 : 3, hits.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HailStormHitsTheCasterOnceAndTheirAttackerForThree(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Hail Storm", ZoneType.Hand);
        var attacker = Creature(game, game.Alice, "Attacker");
        var home = Creature(game, game.Alice, "Home");
        var theirs = Creature(game, game.Bob, "Theirs");
        game.SetTurn(game.Alice, Majik.Core.StateMachine.StepStateType.DeclareAttackers, turn: 3);
        game.Game.BeginCombat(game.Alice).DeclareAttackers([new(attacker, game.Bob)]);
        var hits = game.Record<DamageDealtEvent>();

        game.AddMana(game.Alice, "GGG");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal((3, 1, 0, 19), (attacker.MarkedDamage, home.MarkedDamage, theirs.MarkedDamage, game.Alice.LifeTotal));
        Assert.Equal(3, hits.Count);
        Assert.All(game.Players.Skip(1), player => Assert.Equal(20, player.LifeTotal));
    }
}
