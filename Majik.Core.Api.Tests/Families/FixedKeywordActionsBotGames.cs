using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class FixedKeywordActionsBotGames
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AmassPrefersAnEvasiveArmy(bool client)
    {
        using var game = FourSeats(client);
        var plain = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(2, 2, [CardSubtype.Army]),
            game.Alice, game.Services.Zones);
        var flyer = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(2, 2, [CardSubtype.Army], Keywords: ["Flying"]),
            game.Alice, game.Services.Zones);
        var source = game.Place(game.Alice, "Fearsome Goblin Pair");
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(4, flyer.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(0, plain.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PopulatePrefersTheBestCopiableCreatureToken(bool client)
    {
        using var game = FourSeats(client);
        var weaker = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(1, 1, [CardSubtype.Bear]),
            game.Alice, game.Services.Zones);
        weaker.Counters.Add(CounterType.PlusOnePlusOne, 6);
        var stronger = TokenFactory.CreateOnBattlefield(new TokenFactory.TokenSpec(3, 3, [CardSubtype.Centaur]),
            game.Alice, game.Services.Zones);
        var source = game.Place(game.Alice, "Vitu-Ghazi Guildmage");
        var populate = source.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Definition is ActivatedAbilityDef
            { Effect: EffectDef.KeywordAction { Action: KeywordActionKind.Populate } });
        game.AddMana(game.Alice, "2GW");
        Assert.True(await game.ActivateAsync(game.Alice, populate));
        await game.ResolveAsync();

        var copy = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Alice.Zones.Battlefield.CardsView,
            card => card is Permanent { IsToken: true } && card != weaker && card != stronger));
        Assert.True(copy.HasSubtype(CardSubtype.Centaur));
        Assert.Equal(3, copy.GetEffectivePower());
        Assert.Equal(0, copy.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConnivingBotKeepsAUsableCreatureOverASurplusLand(bool client)
    {
        using var game = FourSeats(client);
        game.SetTurn(game.Bob);
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Forest");
        var bear = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var land = game.Place(game.Alice, "Plains", ZoneType.Library);
        var source = (Permanent)game.Enter(game.Alice, "Raffine's Informant");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, bear.Zone);
        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static TestGame FourSeats(bool client)
    {
        var game = new TestGame(seed: 337, carol: new(), dave: new());
        game.SetAgent(game.Alice, client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 337))
            : new HeuristicBotAgent());
        return game;
    }
}
