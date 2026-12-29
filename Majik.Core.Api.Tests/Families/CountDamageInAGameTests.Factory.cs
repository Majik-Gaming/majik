using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountDamageInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task MunitionsExpertOffersOnlyACreatureOrWalkerAndMayDecline(int seats, bool decline)
    {
        using var game = NewGame(seats);
        var source = GeneratedCreature(game, "Munitions Expert");
        var victim = game.Place(game.Bob, "Wall of Stone");
        var walker = game.Place(game.Bob, "Chandra Nalaar");
        game.Place(game.Alice, "Goblin Piker");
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
            Assert.Equal(2, hit.Amount);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task MalcontentsCountsFriendlyHumansAndHitsAPlayerOrPlaneswalker(int seats, bool aimAtWalker)
    {
        using var game = NewGame(seats);
        var source = GeneratedCreature(game, "Kessig Malcontents");
        var walker = game.Place(game.Bob, "Chandra Nalaar");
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
        Assert.DoesNotContain(human, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task SkredCountsSnowOfSeveralTypesAndNeedsItsTarget(int seats, bool illegal)
    {
        using var game = NewGame(seats);
        game.Place(game.Alice, "Snow-Covered Mountain");
        game.Place(game.Alice, "Icehide Golem");
        game.Place(game.Alice, "Arcum's Astrolabe");
        game.Place(game.Bob, "Snow-Covered Island");
        var victim = game.Place(game.Bob, "Wall of Stone");
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "{R}");

        Assert.True(await game.CastAsync(game.Alice, GeneratedSpell(game, "Skred"), victim));
        if (illegal) game.Leave(victim, ZoneType.Graveyard);
        await game.ResolveAsync();

        if (illegal) Assert.Empty(hits);
        else Assert.Equal(3, Assert.Single(hits).Amount);
    }

    private static Permanent GeneratedCreature(TestGame game, string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.GenerateReplacing(card, typeof(CountDamageInAGameTests)).Card;
        return Assert.IsAssignableFrom<Permanent>(DefinitionBuild.Build(Assert.IsType<GeneratedCard>(generated).Definition, game.Alice));
    }
}
