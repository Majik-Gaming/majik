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
    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 8)]);
        return new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
    }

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

    /// <summary>Converge (CR 106.1, 601.2h): the colors really spent, so one color is one damage.</summary>
    [Theory]
    [InlineData(2, "WUR", 3)]
    [InlineData(4, "WUR", 3)]
    [InlineData(2, "RRR", 1)]
    [InlineData(4, "RRR", 1)]
    public async Task RadiantFlamesDealsTheColorsSpent(int seats, string mana, int dealt)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Radiant Flames", ZoneType.Hand);
        var creatures = game.Players.Select(player => Creature(game, player, "Creature " + player.Name)).ToArray();

        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.All(creatures, creature => Assert.Equal(dealt, creature.MarkedDamage));
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    /// <summary>Devotion counts your permanents' symbols as it resolves (CR 700.5), and hits flyers only.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SkyreapingDealsYourDevotionToGreen(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Skyreaping", ZoneType.Hand);
        Creature(game, game.Alice, "Devout", "{G}{G}");
        Creature(game, game.Bob, "Not Yours", "{G}{G}{G}");
        var flyer = Creature(game, Other(game, seats), "Flyer", keywords: "Flying");
        var ground = Creature(game, Other(game, seats), "Ground");

        game.AddMana(game.Alice, "GG");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal((2, 0), (flyer.MarkedDamage, ground.MarkedDamage));
    }

    /// <summary>Two counts added: your Caves and the Cave cards in your graveyard, and no one else's.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CalamitousCaveInAddsYourCavesAndCaveCards(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Calamitous Cave-In", ZoneType.Hand);
        var cave = CardDefinition.Land("Fixture Cave").WithSubtype(CardSubtype.Cave);
        Fixture(game, game.Alice, cave);
        Fixture(game, game.Bob, cave);
        game.Place(game.Alice, DefinitionBuild.Build(cave.Build(), game.Alice), ZoneType.Graveyard);
        game.Place(game.Bob, DefinitionBuild.Build(cave.Build(), game.Bob), ZoneType.Graveyard);
        var creature = Creature(game, Other(game, seats), "Creature");
        var walker = Walker(game, Other(game, seats), "Their Walker");

        game.AddMana(game.Alice, "RRRR");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal((2, 28), (creature.MarkedDamage, walker.Counters.Count(CounterType.Loyalty)));
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    /// <summary>Every artifact put into a graveyard from the battlefield this turn counts, earlier ones and tokens too;
    /// one that stayed or was exiled does not (CR 608.2h).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StructuralAssaultCountsTheArtifactsThatWentToGraveyardsThisTurn(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Structural Assault", ZoneType.Hand);
        Permanent Artifact(Player owner, string name, params string[] keywords)
        {
            var builder = CardDefinition.Artifact(name, "");
            foreach (var keyword in keywords) builder = builder.WithKeyword(keyword);
            return Fixture(game, owner, builder);
        }

        var earlier = Artifact(game.Bob, "Earlier");
        var exiled = Artifact(game.Bob, "Exiled");
        Artifact(game.Alice, "Mine");
        Artifact(game.Bob, "Theirs");
        var token = Artifact(game.Bob, "Token");
        token.MarkAsToken();
        var kept = Artifact(game.Bob, "Kept", "Indestructible");
        var creature = Creature(game, Other(game, seats), "Creature");
        game.Leave(earlier, ZoneType.Graveyard);
        game.Leave(exiled, ZoneType.Exile);

        game.AddMana(game.Alice, "RRRRR");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, kept.Zone);
        Assert.Equal(4, creature.MarkedDamage);
    }

    /// <summary>Any player's attack fires it once; the attackers declared are hit, and the number is counted as it
    /// resolves, so one removed from combat is hit but not counted (CR 508.3b, 608.2h).</summary>
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, true, false)]
    [InlineData(2, false, true)]
    [InlineData(4, false, true)]
    public async Task LightmineFieldHitsTheDeclaredAttackersForTheNumberAttacking(int seats, bool mine, bool removed)
    {
        using var game = Table(seats);
        game.Place(game.Alice, "Lightmine Field", ZoneType.Battlefield);
        var attacking = mine ? game.Alice : game.Bob;
        var defending = mine ? Other(game, seats) : game.Alice;
        var attackers = new[] { "One", "Two", "Three" }.Select(name => Creature(game, attacking, name)).ToArray();
        var home = Creature(game, attacking, "Home");
        var hits = game.Record<DamageDealtEvent>();
        game.SetTurn(attacking);
        game.Script(attacking).QueueAttackers(new Majik.Core.Players.Agents.CombatPlan(
            [.. attackers.Select(attacker => new Majik.Core.Players.Agents.AttackerDeclaration(attacker, defending))]));
        if (removed)
            game.Script(attacking).QueuePriorityAt(Majik.Core.StateMachine.StepStateType.DeclareAttackers, _ =>
            {
                game.Game.Combat!.RemoveFromCombat(attackers[0]);
                return Majik.Core.Players.Agents.PriorityAction.Pass;
            });

        await game.RunTurnAsync(attacking);

        var dealtByField = hits.Where(hit => hit.DamageType != DamageType.Combat).ToArray();
        Assert.Equal(3, dealtByField.Length);
        Assert.All(dealtByField, hit => Assert.Equal(removed ? 2 : 3, hit.Amount));
        Assert.All(attackers, attacker => Assert.Contains(dealtByField, hit => ReferenceEquals(hit.TargetCard, attacker)));
    }

    /// <summary>The exiled card's power, as the card was given up (CR 118.8, 608.2h).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CorpseExplosionDealsTheExiledCardsPower(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Corpse Explosion", ZoneType.Hand);
        var paid = game.Place(game.Alice, "Hill Giant", ZoneType.Graveyard);
        var creatures = game.Players.Select(player => Creature(game, player, "Creature " + player.Name)).ToArray();
        var walker = Walker(game, Other(game, seats), "Their Walker");

        game.AddMana(game.Alice, "BRR");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, paid.Zone);
        Assert.All(creatures, creature => Assert.Equal(3, creature.MarkedDamage));
        Assert.Equal(27, walker.Counters.Count(CounterType.Loyalty));
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
    }

    /// <summary>A characteristic-defining power is the card's in the graveyard too (CR 604.3).</summary>
    [Fact]
    public async Task CorpseExplosionReadsACharacteristicDefiningPower()
    {
        using var game = Table(2);
        var spell = game.Place(game.Alice, "Corpse Explosion", ZoneType.Hand);
        game.Place(game.Alice, "Tarmogoyf", ZoneType.Graveyard);
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.Place(game.Bob, "Shock", ZoneType.Graveyard);
        var creature = Creature(game, game.Bob, "Creature");

        game.AddMana(game.Alice, "BRR");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(3, creature.MarkedDamage);
    }

    /// <summary>Two damage once for each Aura on that creature, whoever controls the Aura (CR 608.2h, 120.8).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BakisCurseHitsEachCreatureForItsAuras(int seats)
    {
        using var game = Table(seats);
        var spell = game.Place(game.Alice, "Baki's Curse", ZoneType.Hand);
        var two = Creature(game, Other(game, seats), "Two");
        var one = Creature(game, game.Alice, "One");
        var none = Creature(game, Other(game, seats), "None");
        var hits = game.Record<DamageDealtEvent>();
        foreach (var (owner, host) in new[] { (game.Alice, two), (game.Bob, two), (game.Bob, one) })
            ((Permanent)game.Place(owner, "Holy Strength")).AttachTo(host);

        game.AddMana(game.Alice, "UUUU");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal((4, 2, 0), (two.MarkedDamage, one.MarkedDamage, none.MarkedDamage));
        Assert.Equal(2, hits.Count);
    }
}
