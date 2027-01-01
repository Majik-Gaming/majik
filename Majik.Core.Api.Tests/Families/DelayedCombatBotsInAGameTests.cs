using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class DelayedCombatBotsInAGameTests
{
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsCastVenomOnTheirOwnBlockerAndTradeUp(bool client, int seats)
    {
        using var game = Table.New(deck: ["Forest"], atLeast: seats);
        var own = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        attacker.ClearSummoningSickness();
        var venom = (Permanent)game.Place(game.Alice, "Venom", ZoneType.Hand);
        var bot = Bot(game.Alice, client, 593);
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1GG");
        game.Script(game.Alice).OtherTargets = request =>
            bot.ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(venom, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        Assert.Same(own, venom.AttachedTo);

        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Alice)]));
        var blocks = game.Record<CreatureBlocksEvent>();
        await game.RunTurnAsync(game.Bob, turn: 3);
        Assert.Single(blocks);
        Assert.Equal(ZoneType.Graveyard, own.Zone);
        Assert.Equal(ZoneType.Graveyard, attacker.Zone);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task BothBotsKeepTheirCeremonialGuardAgainstAOnePowerAttacker(bool client, int seats)
    {
        using var game = Table.New(deck: ["Plains"], atLeast: seats);
        var guard = (Permanent)game.Place(game.Alice, "Ceremonial Guard", ZoneType.Hand);
        var attacker = (Permanent)game.Place(game.Bob, "Llanowar Elves");
        attacker.ClearSummoningSickness();
        var bot = Bot(game.Alice, client, 594);
        game.SetAgent(game.Alice, bot);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2R");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(guard, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();

        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Alice)]));
        var blocks = game.Record<CreatureBlocksEvent>();
        await game.RunTurnAsync(game.Bob, turn: 3);
        Assert.Empty(blocks);
        Assert.True(guard.IsPresentOnBattlefield);
        Assert.Equal(19, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(79)]
    [InlineData(89)]
    public async Task BothBotsFinishSeededFourSeatGamesAfterCastingDelayedCombatCards(int seed)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 3).ToArray(), Life: 8);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, Bot(player, client: i % 2 == 0, seed + i));
            game.Place(player, "Forest");
            game.Place(player, "Forest");
            game.Place(player, "Forest");
            game.Place(player, "Grizzly Bears");
            game.Place(player, i % 2 == 0 ? "Venom" : "Tangle Asp", ZoneType.Hand);
        }
        var casts = game.Record<SpellCastEvent>();
        using var faults = EngineDiagnostics.Collect();
        await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 24).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Contains(casts, cast => cast.Spell.Card.Name == "Venom");
        Assert.Contains(casts, cast => cast.Spell.Card.Name == "Tangle Asp");
        Assert.Single(game.Players, player => !player.HasLost);
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, PrioritySearchEnabled: false))
        : new HeuristicBotAgent();
}
