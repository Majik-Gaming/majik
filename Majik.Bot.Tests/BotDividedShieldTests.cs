using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Both bots cast a shield when damage is on its way to what is theirs, divide it so that it saves what can be
/// saved, give nothing to an opposing creature, and hold it otherwise (CR 601.2d, 615.7).</summary>
public sealed class BotDividedShieldTests
{
    private static (TestGame Game, IPlayerAgent Bot) Table(bool client, int seats)
    {
        var seat = new TestSeat(Deck: ["Plains", "Forest", "Plains", "Forest"]);
        var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, seed: 1);
        var bot = client
            ? (IPlayerAgent)new BotPlayerAgent(game.Alice, new BotConfig("Damage", RandomSeed: 1, PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        return (game, bot);
    }

    private static async Task BoltAt(TestGame game, Player caster, string name, string mana, params object[] targets)
    {
        var card = game.Place(caster, name, ZoneType.Hand);
        game.AddMana(caster, mana);
        Assert.True(await game.CastAsync(caster, card, targets));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    public async Task TheBotDividesRemedySoThatEveryDyingCreatureLives(bool client, int seats)
    {
        var (game, bot) = Table(client, seats);
        using var _ = game;
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var elves = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var remedy = game.Place(game.Alice, "Remedy", ZoneType.Hand);
        game.SetTurn(game.Bob, turn: 8);
        game.AddMana(game.Alice, "1W");
        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        await BoltAt(game, game.Bob, "Pyroclasm", "1R");
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.Same(remedy, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Battlefield, ZoneType.Battlefield, ZoneType.Graveyard), (bears.Zone, elves.Zone, theirs.Zone));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    public async Task TheBotKeepsItsFogForDamageThatCosts(bool client, int seats)
    {
        var (game, bot) = Table(client, seats);
        using var _ = game;
        game.Place(game.Alice, "Colossal Dreadmaw");
        game.Place(game.Alice, "Blunt the Assault", ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 7);
        game.AddMana(game.Alice, "3G");

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

        Assert.False(action is PriorityAction.CastSpell { Card.Name: "Blunt the Assault" });
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 2)]
    [InlineData(true, 4)]
    public async Task TheBotFogsAnAttackThatWouldHurt(bool client, int seats)
    {
        var (game, bot) = Table(client, seats);
        using var _ = game;
        var dreadmaw = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        game.Place(game.Alice, "Grizzly Bears");
        var blunt = game.Place(game.Alice, "Blunt the Assault", ZoneType.Hand);
        game.SetTurn(game.Bob, StepStateType.DeclareBlockers, turn: 8);
        game.AddMana(game.Alice, "3G");
        // CR 509.1h: the bot waits for blocks, so that a block of its own is not taken for a hit.
        LiveAttack.Declare(game.Bob, game.Alice, dreadmaw).DeclareBlockers([]);
        var life = game.Alice.LifeTotal;

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        Assert.Same(blunt, Assert.IsType<PriorityAction.CastSpell>(action).Card);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();

        using var scope = game.Game.EnterScope();
        Assert.Equal((life + 2, 0), (game.Alice.LifeTotal, DamageFunnel.Deal(game.Alice, 6, dreadmaw, combat: true)));
    }
}
