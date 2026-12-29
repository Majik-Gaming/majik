using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountDamageInAGameTests
{
    [Theory]
    [InlineData(2, 0, false)]
    [InlineData(4, 2, false)]
    [InlineData(4, 1, true)]
    public async Task MunitionsExpertOffersOnlyACreatureOrWalkerAndMayDecline(int seats, int friendlyGoblins, bool decline)
    {
        using var game = NewGame(seats);
        var source = GeneratedCreature(game, "Munitions Expert");
        var victim = game.Place(game.Bob, "Wall of Stone");
        var walker = game.Place(game.Bob, "Chandra Nalaar");
        for (var i = 0; i < friendlyGoblins; i++) game.Place(game.Alice, "Goblin Piker");
        game.Place(game.Bob, "Goblin Piker");
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([victim]);
        game.Script(game.Alice).QueueYesNo(!decline);

        await game.EnterAsync(game.Alice, source);
        await game.ResolveAsync();

        var offered = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Contains(walker, offered);
        Assert.All(offered, target => Assert.IsAssignableFrom<Permanent>(target));
        if (decline) Assert.Empty(hits);
        else
        {
            var hit = Assert.Single(hits);
            Assert.Same(victim, hit.TargetCard);
            Assert.Same(source, hit.SourceCard);
            Assert.Equal(1 + friendlyGoblins, hit.Amount);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task MalcontentsCountsFriendlyHumansAndHitsAPlayerOrPlaneswalker(int seats, bool aimAtWalker)
    {
        using var game = NewGame(seats);
        var source = GeneratedCreature(game, "Kessig Malcontents");
        var walker = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Chandra Nalaar"));
        var loyaltyBefore = walker.Counters.Count(CounterType.Loyalty);
        var human = game.Place(game.Bob, "Elite Vanguard");
        var target = aimAtWalker ? (object)walker : game.Bob;
        if (aimAtWalker) game.Place(game.Alice, "Elite Vanguard");
        var hits = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueTargets([target]);

        await game.EnterAsync(game.Alice, source);
        await game.ResolveAsync();

        var hit = Assert.Single(hits);
        Assert.Equal(aimAtWalker ? 2 : 1, hit.Amount);
        Assert.Same(source, hit.SourceCard);
        Assert.Same(target, (object?)hit.TargetPlayer ?? hit.TargetCard);
        Assert.Equal(loyaltyBefore - (aimAtWalker ? 2 : 0), walker.Counters.Count(CounterType.Loyalty));
        Assert.DoesNotContain(human, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
    }

    [Theory]
    [InlineData(2, 0, false)]
    [InlineData(4, 3, false)]
    [InlineData(4, 3, true)]
    public async Task SkredCountsSnowOfSeveralTypesAndNeedsItsTarget(int seats, int snow, bool illegal)
    {
        using var game = NewGame(seats);
        if (snow > 0)
        {
            game.Place(game.Alice, "Snow-Covered Mountain");
            game.Place(game.Alice, "Icehide Golem");
            game.Place(game.Alice, "Arcum's Astrolabe");
        }
        game.Place(game.Bob, "Snow-Covered Island");
        var victim = game.Place(game.Bob, "Wall of Stone");
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "{R}");

        Assert.True(await game.CastAsync(game.Alice, GeneratedSpell(game, "Skred"), victim));
        if (illegal) game.Leave(victim, ZoneType.Graveyard);
        await game.ResolveAsync();

        if (illegal || snow == 0) Assert.Empty(hits);
        else Assert.Equal(snow, Assert.Single(hits).Amount);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 1)]
    [InlineData(2, 3)]
    [InlineData(4, 5)]
    public async Task TribalFlamesCountsEachBasicLandTypeOnce(int seats, int distinctTypes)
    {
        using var game = NewGame(seats);
        string[] basics = ["Mountain", "Plains", "Swamp", "Island", "Forest"];
        foreach (var land in basics.Take(distinctTypes)) game.Place(game.Alice, land);
        if (distinctTypes >= 3) game.Place(game.Alice, "Mountain");
        game.Place(game.Bob, "Forest");
        game.AddMana(game.Alice, "{1}{R}");
        var hits = game.Record<DamageDealtEvent>();

        Assert.True(await game.CastAsync(game.Alice, GeneratedSpell(game, "Tribal Flames"), game.Bob));
        await game.ResolveAsync();

        if (distinctTypes == 0) Assert.Empty(hits);
        else Assert.Equal(distinctTypes, Assert.Single(hits).Amount);
    }

    private static Permanent GeneratedCreature(TestGame game, string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.GenerateReplacing(card, typeof(CountDamageInAGameTests)).Card;
        return Assert.IsAssignableFrom<Permanent>(DefinitionBuild.Build(Assert.IsType<GeneratedCard>(generated).Definition, game.Alice));
    }
}
