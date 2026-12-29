using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Count damage as it resolves, including both uses of a defined X (CR 107.3c, 608.2b, 608.2h).</summary>
public sealed partial class CountDamageInAGameTests
{
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, false, true)]
    public async Task DomainCountsTypesStillPresent_WhenTheSpellResolves(int seats, bool removeDual, bool moon)
    {
        using var game = NewGame(seats);
        var dual = game.Place(game.Alice, "Sacred Foundry");
        game.Place(game.Alice, moon ? "Stomping Ground" : "Forest");
        game.Place(game.Alice, "Mountain");
        var spell = GeneratedSpell(game, "Tribal Flames");
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(game.Alice, "{1}{R}");

        Assert.True(await game.CastAsync(game.Alice, spell, game.Bob));
        if (removeDual) game.Leave(dual, ZoneType.Graveyard);
        if (moon) game.Place(game.Bob, "Blood Moon");
        await game.ResolveAsync();

        var hit = Assert.Single(hits);
        Assert.Same(spell, hit.SourceCard);
        Assert.Same(game.Bob, hit.TargetPlayer);
        Assert.Equal(moon ? 1 : removeDual ? 2 : 3, hit.Amount);
    }

    [Theory]
    [InlineData(2, 0, false)]
    [InlineData(2, 2, false)]
    [InlineData(4, 4, false)]
    [InlineData(4, 0, true)]
    public async Task DrainUsesTheCount_EvenWhenDamageIsPrevented(int seats, int prevent, bool illegal)
    {
        using var game = NewGame(seats);
        var target = Assert.IsAssignableFrom<Cards.Permanent>(game.Place(game.Bob, "Grizzly Bears"));
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Swamp");
        var spell = GeneratedSpell(game, "Tendrils of Corruption");
        var hits = game.Record<DamageDealtEvent>();
        var before = game.Alice.LifeTotal;
        game.AddMana(game.Alice, "{3}{B}");
        if (prevent > 0) game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(target, prevent));

        Assert.True(await game.CastAsync(game.Alice, spell, target));
        if (illegal) game.Leave(target, ZoneType.Hand);
        await game.ResolveAsync();

        Assert.Equal(illegal ? 0 : 4, game.Alice.LifeTotal - before);
        if (illegal || prevent == 4) Assert.Empty(hits);
        else Assert.Equal(4 - prevent, Assert.Single(hits).Amount);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 0)]
    [InlineData(4, 4)]
    public async Task ACountOfZeroPublishesNoDamage(int seats, int mountains)
    {
        using var game = NewGame(seats);
        var target = game.Place(game.Bob, "Wall of Stone");
        for (var i = 0; i < mountains; i++) game.Place(game.Alice, "Mountain");
        game.Place(game.Bob, "Mountain");
        game.AddMana(game.Alice, "{1}{R}");
        var hits = game.Record<DamageDealtEvent>();
        Assert.True(await game.CastAsync(game.Alice, GeneratedSpell(game, "Spitting Earth"), target));
        await game.ResolveAsync();
        if (mountains == 0) Assert.Empty(hits);
        else Assert.Equal(mountains, Assert.Single(hits).Amount);
    }

    [Fact]
    public async Task TheSweepFreezesOneAmountBeforeAllItsDamage()
    {
        using var game = NewGame(4);
        var spell = GeneratedSpell(game, "Immolating Gyre");
        var counted = game.Place(game.Alice, "Shock", ZoneType.Graveyard);
        game.Place(game.Alice, "Divination", ZoneType.Graveyard);
        var friendly = game.Place(game.Alice, "Grizzly Bears");
        var victims = game.Players.Skip(1).Select(player => game.Place(player, "Hill Giant")).ToArray();
        var walker = game.Place(game.Bob, "Chandra Nalaar");
        var hits = game.Record<DamageDealtEvent>();
        var groups = new List<DamageGroup?>();
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => ReferenceEquals(hit.Source, spell),
            (hit, _) =>
            {
                groups.Add(hit.Group);
                if (groups.Count == 1) game.Services.Zones.MoveCard(counted, ZoneType.Graveyard, ZoneType.Exile, game.Alice);
                return hit;
            }));
        game.AddMana(game.Alice, "{4}{R}{R}");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(4, hits.Count);
        Assert.All(hits, hit => Assert.Equal(2, hit.Amount));
        Assert.All(hits, hit => Assert.Contains(hit.TargetCard!, victims.Append(walker)));
        Assert.DoesNotContain(hits, hit => ReferenceEquals(hit.TargetCard, friendly));
        Assert.Equal(4, groups.Count);
        Assert.NotNull(groups[0]);
        Assert.All(groups, group => Assert.Same(groups[0], group));
        Assert.Equal(ZoneType.Exile, counted.Zone);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task TheInterveningConditionIsCheckedAgain(bool opponentLeaves, bool chooseTarget)
    {
        using var game = NewGame(4);
        var card = EmbeddedCardRepository.Shared.GetByName("Voldaren Ambusher")!;
        var generated = Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(card).Card);
        var source = Assert.IsAssignableFrom<Cards.Permanent>(DefinitionBuild.Build(generated.Definition, game.Alice));
        game.Bob.LoseLife(1);
        var target = game.Place(game.Carol, "Hill Giant");
        game.Script(game.Alice).QueueTargets(chooseTarget ? [target] : []);
        var hits = game.Record<DamageDealtEvent>();
        await game.EnterAsync(game.Alice, source);
        await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        Assert.Single(game.Services.Stack.GetAll());
        var departure = opponentLeaves ? game.Game.ConcedeWhenNextChecked(game.Bob) : Task.CompletedTask;
        await game.ResolveAsync();
        await departure;

        if (opponentLeaves || !chooseTarget) Assert.Empty(hits);
        else Assert.Equal(1, Assert.Single(hits).Amount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsHoldAnEmptySpellAndAimLethalFirst(bool client)
    {
        using var game = NewGame(4);
        var spell = GeneratedSpell(game, "Spire Barrage");
        var small = game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Hill Giant");
        IPlayerAgent bot = client ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 41))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "{4}{R}");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island");
        game.Place(game.Alice, "Great Furnace");

        Assert.False(CastJudge.WouldCast(game.Context(game.Alice), spell));
        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");
        game.Carol.LoseLife(18);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        Assert.True(game.Carol.HasLost);
        Assert.Equal(ZoneType.Battlefield, small.Zone);
    }

    private static TestGame NewGame(int seats) =>
        new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static Cards.Card GeneratedSpell(TestGame game, string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        // Also exercises the same printed definition before the handwritten registration is replaced.
        var result = DefinitionGenerator.GenerateReplacing(card, typeof(CountDamageInAGameTests));
        Assert.Empty(result.Refusals);
        return game.Place(game.Alice, Assert.IsAssignableFrom<Cards.Card>(
            DefinitionBuild.Build(Assert.IsType<GeneratedCard>(result.Card).Definition, game.Alice)), ZoneType.Hand);
    }
}
