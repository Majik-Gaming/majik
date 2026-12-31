using FluentAssertions;
using Majik.Bot.Tests.Helpers;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

/// <summary>CR 601.2b, 702.33g: a spell whose only target needs the kicker is one the bot casts kicked, never unkicked.</summary>
public sealed class KickedOnlyTargetBotTests
{
    [Fact]
    public async Task TheBotKicksARemovalSpellThatOnlyHasATargetWhenKicked()
    {
        var s = new BotTestScenario();
        foreach (var land in new[] { "Forest", "Forest", "Swamp", "Swamp" }) s.Game.Place(s.Self, land, ZoneType.Battlefield);
        s.Game.Place(s.Opponent, "Hill Giant", ZoneType.Battlefield);
        var card = s.Game.Place(s.Self, "Tear Asunder", ZoneType.Hand);
        var bot = new BotPlayerAgent(s.Self, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));

        var chosen = await bot.ChoosePriorityActionAsync(s.Game.Context(s.Self));

        var cast = chosen.Should().BeOfType<PriorityAction.CastSpell>().Subject;
        cast.Card.Should().BeSameAs(card);
        cast.AdditionalCosts.Should().ContainSingle(cost => cost is KickerAdditionalCost);
    }

    // CR 702.33a: the kicker is optional; without the mana for it the bot casts the printed spell.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task TheBotKicksWhenItCanPayTheKicker_AndCastsItUnkickedWhenItCannot(int lands, bool kicked)
    {
        var s = new BotTestScenario();
        foreach (var land in new[] { "Forest", "Forest", "Swamp", "Swamp" }.Take(lands))
            s.Game.Place(s.Self, land, ZoneType.Battlefield);
        s.Game.Place(s.Opponent, "Glorious Anthem", ZoneType.Battlefield);
        s.Game.Place(s.Opponent, "Hill Giant", ZoneType.Battlefield);
        s.Game.Place(s.Self, "Tear Asunder", ZoneType.Hand);
        var bot = new BotPlayerAgent(s.Self, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));

        var chosen = await bot.ChoosePriorityActionAsync(s.Game.Context(s.Self));

        (chosen.Should().BeOfType<PriorityAction.CastSpell>().Subject.AdditionalCosts?.Count ?? 0).Should().Be(kicked ? 1 : 0);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task TheBotBuysEachLinkedKickerThatHasAUsefulTarget(bool artifact, int expected)
    {
        var s = new BotTestScenario();
        foreach (var land in new[] { "Forest", "Forest", "Plains", "Mountain", "Mountain" })
            s.Game.Place(s.Self, land, ZoneType.Battlefield);
        if (artifact) s.Game.Place(s.Opponent, "Mind Stone", ZoneType.Battlefield);
        var card = s.Game.Place(s.Self, "Thornscape Battlemage", ZoneType.Hand);
        var bot = new BotPlayerAgent(s.Self, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1));

        var chosen = (await bot.ChoosePriorityActionAsync(s.Game.Context(s.Self)))
            .Should().BeOfType<PriorityAction.CastSpell>().Subject;
        chosen.Card.Should().BeSameAs(card);
        chosen.AdditionalCosts.Should().HaveCount(expected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EachBotCastsCetavolverKickedWithManaToSpare(bool client)
    {
        using var game = new TestGame(playersGame: true);
        var player = game.Alice;
        var card = game.Place(player, "Cetavolver", ZoneType.Hand);
        game.AddMana(player, "{3}{U}{R}{G}");
        IPlayerAgent bot = client
            ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
            : new HeuristicBotAgent();

        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(player)));
        Assert.Same(card, cast.Card);
        Assert.True(await game.ActAsync(player, cast));
        Assert.True(Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top).WasKicked);
    }

    [Theory]
    [InlineData("Apex Hawks", 309, true)]
    [InlineData("Thornscape Battlemage", 727, false)]
    public async Task BothBotsFinishAFourSeatGameWithKickers(string name, int seed, bool clientCasts)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Plains", 5)]);
        using var game = new TestGame(Seat(), Seat(), Seat(), seed, dave: Seat(), playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == clientCasts
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i))
                : new HeuristicBotAgent());
        }
        foreach (var land in new[] { "Forest", "Forest", "Mountain", "Plains", "Plains" })
            game.Place(game.Alice, land);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 30).WaitAsync(HangGuard.Bound);

        Assert.Contains(casts, cast => cast.Spell.Card == card);
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Equal(0, game.Services.Decisions.FallbacksTaken);
        Assert.Equal(0, game.Services.Decisions.IllegalAnswers(SeatKind.Bot));
    }
}
