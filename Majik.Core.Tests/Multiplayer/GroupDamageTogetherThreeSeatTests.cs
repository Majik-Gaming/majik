using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 102.2, 608.2f: with three seats, a sentence of damage or life loss names the opponent chosen, or each
/// opponent, and no one else.</summary>
public sealed class GroupDamageTogetherThreeSeatTests
{
    private static Permanent Creature(TestGame game, Player owner) => (Permanent)game.Place(owner,
        DefinitionBuild.Build(CardDefinition.Creature("Creature of " + owner.Name, "", 1, 30).Build(), owner));

    [Fact]
    [ThreeSeatProof("Simoon", 1, OpponentWordings.TargetOpponent)]
    public async Task SimoonHitsOnlyTheThirdSeatsCreatures()
    {
        using var game = new TestGame(carol: new());
        var spell = game.Place(game.Alice, "Simoon", ZoneType.Hand);
        var creatures = game.Players.Select(seat => Creature(game, seat)).ToArray();
        game.AddMana(game.Alice, "RG");

        Assert.True(await game.CastAsync(game.Alice, spell, game.Carol));
        await game.ResolveAsync();

        Assert.Equal(new object[] { game.Bob, game.Carol },
            Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        Assert.Equal(new[] { 0, 0, 1 }, creatures.Select(creature => creature.MarkedDamage));
    }

    [Fact]
    [ThreeSeatProof("Seismic Wave", 1, OpponentWordings.TargetOpponent)]
    public async Task SeismicWaveHitsTheChosenOpponentsCreaturesBesideItsOtherTarget()
    {
        using var game = new TestGame(carol: new());
        var spell = game.Place(game.Alice, "Seismic Wave", ZoneType.Hand);
        var creatures = game.Players.Select(seat => Creature(game, seat)).ToArray();
        game.AddMana(game.Alice, "RRR");

        Assert.True(await game.CastAsync(game.Alice, spell, creatures[1], game.Carol));
        await game.ResolveAsync();

        Assert.Equal(new object[] { game.Bob, game.Carol },
            game.Script(game.Alice).TargetRequestsSeen[^1].LegalCandidates);
        Assert.Equal(new[] { 0, 2, 1 }, creatures.Select(creature => creature.MarkedDamage));
    }

    [Fact]
    [ThreeSeatProof("Fanatic of Mogis", 1, OpponentWordings.EachOpponent)]
    public async Task FanaticOfMogisDealsTheDevotionToBothOpponents()
    {
        using var game = new TestGame(carol: new());
        var fanatic = game.Place(game.Alice, "Fanatic of Mogis", ZoneType.Hand);
        game.Place(game.Alice, "Mons's Goblin Raiders");
        game.Place(game.Bob, "Mons's Goblin Raiders");
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "RRRR");

        Assert.True(await game.CastAsync(game.Alice, fanatic));
        await game.ResolveAsync();

        Assert.Equal(new[] { 20, 18, 18 }, game.Players.Select(seat => seat.LifeTotal));
        Assert.Equal(2, hits.Count);
    }

    [Fact]
    [ThreeSeatProof("Radiant Epicure", 1, OpponentWordings.EachOpponent)]
    public async Task RadiantEpicureDrainsBothOpponentsByTheColorsSpent()
    {
        using var game = new TestGame(carol: new());
        var epicure = game.Place(game.Alice, "Radiant Epicure", ZoneType.Hand);
        game.AddMana(game.Alice, "WURGB");

        Assert.True(await game.CastAsync(game.Alice, epicure));
        await game.ResolveAsync();

        Assert.Equal(new[] { 25, 15, 15 }, game.Players.Select(seat => seat.LifeTotal));
    }
}
