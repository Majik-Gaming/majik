using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Activating;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Both bots leave a gain alone that a standing rule turns into a loss or into nothing (CR 119.7, 614.6), far from
/// their last life as well.</summary>
public sealed class BotsAndReplacedLifeGainTests
{
    private static IPlayerAgent Bot(TestGame game, bool client)
    {
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        return bot;
    }

    [Theory]
    [InlineData(false, "Tainted Remedy")]
    [InlineData(true, "Tainted Remedy")]
    [InlineData(false, "Knight of Dusk's Shadow")]
    [InlineData(true, "Knight of Dusk's Shadow")]
    public async Task ASpellThatOnlyGainsLifeWaitsUntilTheRuleHasGone(bool client, string rule)
    {
        using var game = new TestGame();
        var standing = game.Place(game.Bob, rule);
        var spell = game.Place(game.Alice, "Chaplain's Blessing", ZoneType.Hand);
        game.Place(game.Alice, "Plains");
        var bot = Bot(game, client);

        Assert.False(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)) is PriorityAction.CastSpell);
        game.Leave(standing, ZoneType.Exile);
        Assert.Same(spell, Assert.IsType<PriorityAction.CastSpell>(
            await bot.ChoosePriorityActionAsync(game.Context(game.Alice))).Card);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAbilityThatOnlyGainsLifeIsNotActivatedForALoss(bool client)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Tainted Remedy");
        game.Place(game.Alice, "Braidwood Cup");
        Bot(game, client);
        var activated = game.Record<AbilityActivatedEvent>();
        var life = game.Alice.LifeTotal;

        await game.RunTurnAsync(game.Alice);

        Assert.DoesNotContain(activated, e => e.Ability.Source is ICard { Name: "Braidwood Cup" });
        Assert.Equal(life, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotDoesNotPayForAGainThatIsALoss(bool client)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Tainted Remedy");
        game.Place(game.Alice, "Crystal Rod");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Island");
        var spell = game.Place(game.Alice, "Divination", ZoneType.Hand);
        Bot(game, client);
        var life = game.Alice.LifeTotal;

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(life, game.Alice.LifeTotal);
    }

    // Umezawa's Charm: +2/+2, -1/-1 or a gain of 2. With no creature only the gain can be chosen.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheClientBotTakesTheGainOfAModalSpellOnlyWhenItIsOne(bool remedied)
    {
        using var game = new TestGame();
        if (remedied) game.Place(game.Bob, "Tainted Remedy");
        var charm = game.Place(game.Alice, "Umezawa's Charm", ZoneType.Hand);
        game.Place(game.Alice, "Swamp");
        game.Place(game.Alice, "Swamp");
        game.Alice.LoseLife(game.Alice.LifeTotal - 7);
        Bot(game, client: true);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(remedied ? 7 : 9, game.Alice.LifeTotal);
        Assert.Equal(remedied ? ZoneType.Hand : ZoneType.Graveyard, charm.Zone);
    }
}
