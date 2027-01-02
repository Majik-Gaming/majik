using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AnnouncedTargetCountInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GridlockTapsExactlyTwoNonlandsTogether(int seats)
    {
        using var game = NewGame(seats);
        var gridlock = Card(game, "Gridlock", "Instant", "{X}{U}", "Tap X target nonland permanents.", ZoneType.Hand);
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Runeclaw Bear");
        var land = (Permanent)game.Place(game.Bob, "Forest");
        game.AddMana(game.Alice, "4U");
        ChooseNumber? number = null;
        game.Services.Decisions.Decided += entry => number = entry.Decision as ChooseNumber ?? number;
        game.Script(game.Alice).QueueX(2);
        game.Script(game.Alice).QueueTargets([first, second]);
        var taps = new List<bool>();
        game.Services.EventBus.Subscribe<PermanentTappedEvent>(_ => taps.Add(first.IsTapped && second.IsTapped));

        Assert.True(await game.CastAsync(game.Alice, gridlock), string.Join("\n", game.Script(game.Alice).ActionsReversed));
        Assert.NotNull(number);
        Assert.Equal(0, number.Min);
        Assert.Equal(2, number.Max);
        Assert.False(number.Check(3).IsLegal);
        var targets = game.Script(game.Alice).TargetRequestsSeen[^1];
        Assert.Equal(2, targets.MinTargets);
        Assert.Equal(2, targets.MaxTargets);
        Assert.DoesNotContain(land, targets.LegalCandidates);
        Assert.Equal(2, game.Alice.ManaPool.Total);
        await game.ResolveAsync();

        Assert.Equal(new[] { true, true }, taps);
        Assert.False(land.IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FloodwaterDamPaysTwoManaPerTarget(int seats)
    {
        using var game = NewGame(seats);
        var dam = Card(game, "Floodwater Dam", "Artifact", "{3}", "{X}{X}{1}, {T}: Tap X target lands.", ZoneType.Battlefield);
        var lands = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Bob, "Forest")).ToArray();
        var ability = Assert.Single(dam.Abilities.OfType<ActivatedAbility>());
        game.AddMana(game.Alice, "5");
        game.Script(game.Alice).QueueX(3);
        game.Script(game.Alice).QueueX(2);
        game.Script(game.Alice).QueueTargets([lands[0], lands[1]]);

        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.Equal(0, game.Alice.ManaPool.Total);
        await game.ResolveAsync();

        Assert.True(lands[0].IsTapped);
        Assert.True(lands[1].IsTapped);
        Assert.False(lands[2].IsTapped);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task XTargetLandsAreDifferentLands(int seats)
    {
        using var game = NewGame(seats);
        var helix = game.Place(game.Alice, "Mishra's Helix");
        var forest = (Permanent)game.Place(game.Players[^1], "Forest");
        var island = (Permanent)game.Place(game.Players[^1], "Island");
        game.AddMana(game.Alice, "2");
        ChooseTargets? question = null;
        game.Services.Decisions.Decided += entry => question = entry.Decision as ChooseTargets ?? question;
        game.Script(game.Alice).QueueX(2);
        game.Script(game.Alice).QueueTargets([forest, island]);

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(helix.Abilities.OfType<ActivatedAbility>())));
        Assert.NotNull(question);
        Assert.False(question.Check([forest, forest]).IsLegal); // CR 601.2c
        Assert.True(question.Check([forest, island]).IsLegal);
        await game.ResolveAsync();

        Assert.True(forest.IsTapped);
        Assert.True(island.IsTapped);
    }

    [Fact]
    public async Task GridlockBoundsXByOneHundredTargetsEvenWithMuchMoreMana()
    {
        using var game = NewGame(2);
        var spell = game.Place(game.Alice, "Gridlock", ZoneType.Hand);
        var targets = Enumerable.Range(0, 100).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        game.AddMana(game.Alice, "10000U");
        ChooseNumber? number = null;
        game.Services.Decisions.Decided += entry => number = entry.Decision as ChooseNumber ?? number;
        game.Script(game.Alice).QueueX(targets.Length);
        game.Script(game.Alice).QueueTargets([.. targets]);

        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.NotNull(number);
        Assert.Equal(targets.Length, number.Max);
        Assert.False(number.Check(targets.Length + 1).IsLegal);
        await game.ResolveAsync();

        Assert.All(targets, target => Assert.True(target.IsTapped));
    }

    [Fact]
    public async Task GridlockCopyKeepsXAndOriginalStillTapsItsRemainingTarget()
    {
        using var game = NewGame(3);
        var original = game.Place(game.Alice, "Gridlock", ZoneType.Hand);
        var originalTargets = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        var copyTargets = Enumerable.Range(0, 2).Select(_ => (Permanent)game.Place(game.Carol, "Runeclaw Bear")).ToArray();
        game.AddMana(game.Alice, "2U");
        game.Script(game.Alice).QueueX(2);
        game.Script(game.Alice).QueueTargets([.. originalTargets]);
        Assert.True(await game.CastAsync(game.Alice, original));

        var copies = game.Record<SpellCopiedEvent>();
        var reverberate = game.Place(game.Carol, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Carol, "RR");
        game.Script(game.Carol).QueueTargets([Assert.Single(game.Services.Stack.GetAll())]);
        foreach (var target in copyTargets) game.Script(game.Carol).QueueTargets([target]);
        Assert.True(await game.CastAsync(game.Carol, reverberate));
        using (game.Game.EnterScope())
        {
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context(game.Alice));
            game.Services.Zones.MoveCard(originalTargets[0], ZoneType.Battlefield, ZoneType.Exile);
        }
        var copy = Assert.IsType<Spell>(Assert.Single(copies).Spell);
        Assert.Equal(2, copy.ChosenX);
        Assert.Equal(copyTargets, copy.ChosenTargets.Cast<Permanent>());
        await game.ResolveAsync();

        Assert.All(copyTargets, target => Assert.True(target.IsTapped));
        Assert.False(originalTargets[0].IsTapped);
        Assert.True(originalTargets[1].IsTapped);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsWaitForUsefulTargetsAndPayOnlyForThose(int seats, bool shipped)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.SetTurn(you);
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Midrange", seed: 7626, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var spell = game.Place(you, "Gridlock", ZoneType.Hand);
        var friendly = (Permanent)game.Place(you, "Grizzly Bears");
        friendly.ClearSummoningSickness();
        game.AddMana(you, "5U");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        var enemies = Enumerable.Range(0, 2)
            .Select(_ => (Permanent)game.Place(game.Players[^1], "Runeclaw Bear")).ToArray();
        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, action.Card);
        Assert.True(await game.ActAsync(you, action));
        Assert.Equal(3, you.ManaPool.Total);
        await game.ResolveAsync();

        Assert.All(enemies, enemy => Assert.True(enemy.IsTapped));
        Assert.False(friendly.IsTapped);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsSpendOneOnCandelabraToRecoverTwoMana(int seats, bool shipped)
    {
        using var game = NewGame(seats);
        var you = game.Alice;
        game.SetTurn(you);
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Midrange", seed: 7626, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var candelabra = game.Place(you, "Candelabra of Tawnos");
        var forest = (Permanent)game.Place(you, "Forest");
        forest.Tap();
        game.AddMana(you, "5");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        var city = (Permanent)game.Place(you, "City of Traitors");
        city.Tap();
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(candelabra, action.Ability.Source);
        Assert.True(await game.ActAsync(you, action));
        Assert.Equal(4, you.ManaPool.Total);
        await game.ResolveAsync();

        Assert.True(forest.IsTapped);
        Assert.False(city.IsTapped);
    }

    private static TestGame NewGame(int seats) => new(carol: seats >= 3 ? new() : null, dave: seats == 4 ? new() : null);

    private static ICard Card(TestGame game, string name, string type, string cost, string text, ZoneType zone)
    {
        var result = DefinitionGenerator.Generate(new CardEntity
        {
            Name = name, TypeLine = type, ManaCost = cost, Layout = "normal", OracleText = text,
        });
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        return game.Place(game.Alice, DefinitionBuild.Build(result.Card!.Definition, game.Alice), zone);
    }
}
