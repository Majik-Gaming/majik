using Majik.Core.Api.Tests.NodePilot;
using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class CountedTokenBatchesInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ElvenAmbushCountsAtResolutionAndCreatesOneBatch(int seats, bool doubleTokens)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(you, "Llanowar Elves");
        game.Place(you, "Llanowar Elves");
        var removed = game.Place(you, "Llanowar Elves");
        game.Place(game.Bob, "Llanowar Elves");
        if (doubleTokens) await ScenarioKit.PutReplacement(game, you, "Parallel Lives");

        var spell = game.Place(you, "Elven Ambush", ZoneType.Hand);
        game.AddMana(you, "3G");
        Assert.True(await game.CastAsync(you, spell),
            $"{CardImplementation.RefusalOf(spell)?.Reason} {string.Join(" ", game.Script(you).ActionsReversed)}");
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", removed);
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, removed.Zone);
        var entries = moves.Where(move => move.ToZone == ZoneType.Battlefield
            && move.Card is Permanent { IsToken: true }).ToArray();
        Assert.Equal(doubleTokens ? 4 : 2, entries.Length);
        Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
        Assert.All(entries, move =>
        {
            var token = Assert.IsAssignableFrom<Permanent>(move.Card);
            Assert.Equal("Elf Warrior Token", token.Name);
            Assert.Same(you, token.Controller);
        });
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsPassWithNoElvesAndCastForTheirOwnElf(int seats, bool shipped)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, seed: 661);
        var you = game.Alice;
        game.SetTurn(you);
        var spell = game.Place(you, "Elven Ambush", ZoneType.Hand);
        game.Place(game.Bob, "Llanowar Elves");
        game.Place(you, "Grizzly Bears");
        game.AddMana(you, "3G");
        IPlayerAgent bot = shipped
            ? new BotPlayerAgent(you, new BotConfig("Burn", RandomSeed: 661, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();

        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        game.Place(you, "Llanowar Elves");
        var choice = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, choice.Card);
        Assert.True(await game.ActAsync(you, choice));
        await game.ResolveAsync();
        Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>(), token => token.IsToken);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConvergeCountsTheActualPaymentButNoPaymentForTheCopy(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        game.SetTurn(you);
        await ScenarioKit.Cast(game, you, "Unified Front", "WUBC");
        await ScenarioKit.Cast(game, game.Bob, "Twincast", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Equal(3, you.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken));
        Assert.Empty(game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task CountsEachCardOnceEvenWithBothSpellTypes(int cards)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var both = CardDefinition.Sorcery("Fixture both spell types", "").WithType(CardType.Instant).Build();
        for (var i = 0; i < cards; i++)
            game.Place(you, DefinitionBuild.Build(both, you), ZoneType.Graveyard);
        game.Place(game.Bob, "Shock", ZoneType.Graveyard);
        game.Place(you, "Island", ZoneType.Graveyard);

        await ScenarioKit.Cast(game, you, "Rise from the Tides", "5U");
        await game.ResolveAsync();

        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(cards, tokens.Length);
        Assert.All(tokens, token => Assert.True(token.IsTapped));
    }
}
