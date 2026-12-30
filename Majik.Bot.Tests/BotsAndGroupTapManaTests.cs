using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests;

/// <summary>CR 605.1a, 611.3a — a bot is given the spells the granted mana pays for, its payment can come from the
/// creatures of the group, and its games with such cards go on.</summary>
[Trait("NotAGuard", "plays its own games")]
public sealed class BotsAndGroupTapManaTests(ITestOutputHelper output)
{
    private const string Brightcap = "Brightcap Badger // Fungus Frolic";

    [Theory]
    [InlineData("heuristic")]
    [InlineData("frozen-fb1")]
    public async Task ABotTapsItsLandFirst_ThenPaysWithItsFungiAlone(string strategy)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Brightcap);
        var forest = (Permanent)game.Place(you, "Forest");
        var fungus = (Permanent)game.Place(you, "Spore Crawler");
        var spare = (Permanent)game.Place(you, "Spore Crawler");
        var bear = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var elves = game.Place(you, "Llanowar Elves", ZoneType.Hand);
        game.SetAgent(you, BotSeat.Create(you, "Default", 1, strategy));
        game.SetTurn(you);

        var casts = LegalActionEnumerator.ForPriority(game.Context(you), you).OfType<PriorityAction.CastSpell>().ToList();
        casts.Select(cast => cast.Card).Should().Contain([bear, elves]);

        (await game.ActAsync(you, casts.First(cast => ReferenceEquals(cast.Card, elves)))).Should().BeTrue();
        output.WriteLine($"one mana: forest {forest.IsTapped}, creatures {fungus.IsTapped}/{spare.IsTapped}");
        forest.IsTapped.Should().BeTrue("a land pays before a creature");
        fungus.IsTapped.Should().BeFalse();
        spare.IsTapped.Should().BeFalse();
        // With priority again the bot casts the two-mana spell itself; only the two Fungi are left to pay with.
        await game.ResolveAsync();
        bear.Zone.Should().Be(ZoneType.Battlefield);
        fungus.IsTapped.Should().BeTrue();
        spare.IsTapped.Should().BeTrue();
    }

    // CR 601.2g — the Fungi entered before the Forests: the bot's payment still leaves them able to attack.
    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    [InlineData("frozen-fb1")]
    public async Task ABotLeavesFungiUntappedWhileForestsPay(string strategy)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Brightcap);
        var fungi = new[] { (Permanent)game.Place(you, "Spore Crawler"), (Permanent)game.Place(you, "Spore Crawler") };
        var forests = new[] { (Permanent)game.Place(you, "Forest"), (Permanent)game.Place(you, "Forest") };
        var bear = game.Place(you, "Grizzly Bears", ZoneType.Hand);
        game.SetAgent(you, BotSeat.Create(you, "Default", 1, strategy));
        game.SetTurn(you);

        var cast = LegalActionEnumerator.ForPriority(game.Context(you), you).OfType<PriorityAction.CastSpell>()
            .First(action => ReferenceEquals(action.Card, bear));
        (await game.ActAsync(you, cast)).Should().BeTrue();

        forests.Should().OnlyContain(forest => forest.IsTapped);
        fungi.Should().OnlyContain(fungus => !fungus.IsTapped);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("frozen-fb1")]
    public async Task SleepAimsAtTheTappedArmyThatWouldUntapNext(string strategy)
    {
        using var game = new TestGame(carol: new(Deck: ["Island"]), dave: new());
        var self = game.Alice;
        game.SetAgent(self, BotSeat.Create(self, "Default", 1, strategy));
        game.SetTurn(self);
        var sleep = game.Place(self, "Sleep", ZoneType.Hand);
        game.AddMana(self, "2UU");
        var own = (Permanent)game.Place(self, "Hill Giant");
        var small = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var threats = new[] { (Permanent)game.Place(game.Carol, "Hill Giant"), (Permanent)game.Place(game.Carol, "Hill Giant") };
        foreach (var threat in threats) threat.Tap();

        var cast = Assert.Single(LegalActionEnumerator.ForPriority(game.Context(self), self)
            .OfType<PriorityAction.CastSpell>(), action => action.Card == sleep);
        Assert.True(await game.ActAsync(self, cast));
        var spell = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
        Assert.Same(game.Carol, Assert.Single(spell.ChosenTargets));
        await game.ResolveAsync();
        await game.RunTurnAsync(game.Carol, 3);

        Assert.False(own.IsTapped);
        Assert.False(small.IsTapped);
        Assert.All(threats, threat => Assert.True(threat.IsTapped));
    }

    [Theory]
    [InlineData(0, ZoneType.Hand)]
    [InlineData(1, ZoneType.Graveyard)]
    public async Task TheBotKeepsSleepWhileNoOpponentHasACreature(int creatures, ZoneType expected)
    {
        using var game = new TestGame(new(Deck: ["Island", "Island"]), new(Deck: ["Island", "Island"]));
        var self = game.Alice;
        game.SetAgent(self, BotSeat.Create(self, "Default", 1, "heuristic"));
        for (var i = 0; i < 4; i++) game.Place(self, "Island");
        ((Permanent)game.Place(self, "Hill Giant")).ClearSummoningSickness();
        for (var i = 0; i < creatures; i++) game.Place(game.Bob, "Grizzly Bears");
        var sleep = game.Place(self, "Sleep", ZoneType.Hand);

        await game.RunTurnAsync(self, 3);

        Assert.Equal(expected, sleep.Zone);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void SleepTargetScoringKeepsAllocationBounded(int creatures)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var card = game.Place(game.Alice, "Sleep", ZoneType.Hand);
        var effect = card.Definition!.Faces[0].Spell!.Effect;
        var target = new TargetRequest("target player", 1, 1, [game.Bob, game.Carol]);
        for (var i = 0; i < creatures; i++) game.Place(game.Carol, "Hill Giant");
        var context = game.Context(game.Alice);

        var best = Assert.Single(GroupTapPolicy.ChooseTarget(context, target, effect, 0)!);
        Assert.Same(creatures == 0 ? game.Bob : game.Carol, best);
        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 20; i++) _ = GroupTapPolicy.ChooseTarget(context, target, effect, 0);
        }).AtMost(16_384);
        output.WriteLine($"{creatures} creatures: {bytes} allocated bytes over 20 choices");
    }

    [Theory]
    [InlineData("heuristic", 1)]
    [InlineData("heuristic", 2)]
    [InlineData("frozen-fb1", 1)]
    public async Task BotGamesWithTheseCards_ReachTheirLastTurn(string strategy, int seed)
    {
        string[] block = ["Forest", Brightcap, "Citanul Hierophants", "Forest", "Grizzly Bears", "Craw Wurm", "Forest",
            "Spore Crawler", "Llanowar Elves", "Forest"];
        var deck = Enumerable.Range(0, 4).SelectMany(i => block.Skip((seed + i) % block.Length).Concat(block.Take((seed + i) % block.Length))).ToArray();
        using var game = new TestGame(alice: new(Life: 80, Deck: deck), bob: new(Life: 80, Deck: deck), seed: seed);
        var casts = game.Record<SpellCastEvent>();
        foreach (var player in game.Players) game.SetAgent(player, BotSeat.Create(player, "Default", seed, strategy));

        (await game.PlayFromStartAsync(game.Alice, turns: 16)).Should().NotBeNull();

        casts.Select(cast => cast.Spell.Card.Name).Should().Contain("Brightcap Badger");
    }
}
