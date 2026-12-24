using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "When this creature dies, it deals N damage ...": the source deals the damage as it last existed (CR 113.7a, 608.2h), so
/// its lifelink (CR 702.15e), deathtouch (CR 702.2e) and infect (CR 702.90c) apply though it is in the graveyard, and the
/// controller of the ability is the last controller of the permanent (CR 603.3a, 603.10a). A token that is a copy deals it
/// too (CR 707.2).
/// </summary>
public sealed class DepartedSourceDamageInAGameTests
{
    private static Permanent Source(TestGame game, Player owner, string? keyword)
    {
        var frame = TriggerProductGame.Frame("When this creature dies", "it deals 2 damage to any target");
        Assert.NotNull(CardText.Families.TriggeredLineFamily.ProofOf(frame));
        var definition = CardDefinition.Creature("Fixture Source", "", 1, 1).WithAbility(frame);
        if (keyword is not null) definition.WithKeyword(keyword);
        return (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner));
    }

    private static Permanent Bulwark(TestGame game, Player owner) => (Permanent)game.Place(owner,
        (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Bulwark", "", 1, 20).Build(), owner));

    private static TestGame Seats(int seats) => seats == 2
        ? new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library))
        : new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
            carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LifelinkGainsForTheLastController(int seats)
    {
        using var game = Seats(seats);
        var source = Source(game, game.Alice, "Lifelink");
        source.ChangeController(game.Bob);
        game.Script(game.Bob).QueueTargets([game.Alice]);

        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(18, game.Alice.LifeTotal);
        Assert.Equal(22, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DeathtouchDestroysTheCreatureItDamages(int seats)
    {
        using var game = Seats(seats);
        var source = Source(game, game.Alice, "Deathtouch");
        var victim = Bulwark(game, game.Bob);
        game.Script(game.Alice).QueueTargets([victim]);

        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task InfectGivesPoisonAndNoLifeLoss(int seats)
    {
        using var game = Seats(seats);
        var source = Source(game, game.Alice, "Infect");
        game.Script(game.Alice).QueueTargets([game.Bob]);

        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(2, game.Bob.PoisonCounters);
    }

    // CR 707.2: the copy has the line, and the copy's own death deals the damage from the copy.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATokenCopyDealsTheDamageAsItDies(int seats)
    {
        using var game = Seats(seats);
        var original = Source(game, game.Alice, "Lifelink");
        Permanent token;
        using (game.Game.EnterScope())
            token = Majik.Core.Tokens.TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones).Single();
        game.Script(game.Alice).QueueTargets([game.Bob]);

        game.Leave(token, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(22, game.Alice.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, original.Zone);
    }
}
