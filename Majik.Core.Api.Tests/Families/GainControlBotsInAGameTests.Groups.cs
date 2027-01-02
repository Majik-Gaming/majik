using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GainControlBotsInAGameTests
{
    [Theory]
    [InlineData(true, "Reins of Power", "2UU")]
    [InlineData(false, "Reins of Power", "2UU")]
    [InlineData(true, "Twist Allegiance", "6R")]
    [InlineData(false, "Twist Allegiance", "6R")]
    public async Task TheBotTradesOnlyWhenTheNewAttackersBeatTheOnesItGivesUp(bool client, string name, string mana)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(4);
        var ours = Put(game, game.Alice, "Craw Wurm");
        Put(game, game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Alice, turn: 2);
        game.AddMana(game.Alice, mana);
        var bot = SeatBot(game, client);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));

        var foe = game.Players[^1];
        var first = Put(game, foe, "Craw Wurm");
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        var second = Put(game, foe, "Grizzly Bears");
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(game.Alice)));
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(game.Alice, cast));
        await game.ResolveAsync();
        Assert.Same(foe, ours.Controller);
        Assert.Same(game.Alice, first.Controller);
        Assert.Same(game.Alice, second.Controller);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheBotWaitsForASwingBeforeCastingInsurrection(bool client, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var spell = game.Place(you, "Insurrection", ZoneType.Hand);
        Put(game, foe, "Ornithopter");
        game.SetTurn(you, turn: 2);
        game.AddMana(you, "5RRR");
        var bot = SeatBot(game, client);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        var own = Put(game, you, "Grizzly Bears");
        var target = Put(game, foe, "Craw Wurm");
        target.Tap();
        game.SetTurn(you, StepStateType.PostCombatMain, turn: 2);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        game.SetTurn(you, turn: 3);
        var cast = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, cast.Card);
        Assert.True(await game.ActAsync(you, cast));
        await game.ResolveAsync();
        Assert.Same(you, own.Controller);
        Assert.Same(you, target.Controller);
        Assert.Contains((await bot.DeclareAttackersAsync(game.Context(you), [target])).Attackers,
            attack => attack.Attacker == target);
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(foe, target.Controller);
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task TheBotUsesHomewardPathToRecoverItsCreature(bool client, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var land = Put(game, you, "Homeward Path");
        var own = Put(game, you, "Craw Wurm");
        var other = Put(game, foe, "Grizzly Bears");
        game.SetTurn(you, turn: 2);
        var bot = SeatBot(game, client);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        game.Services.Effects.Register(ControlEffects.Gain(own, foe));
        await Activate(game, bot, land);
        Assert.Same(you, own.Controller);
        Assert.Same(foe, other.Controller);
        Assert.True(land.IsTapped);
    }

    [Theory]
    [InlineData(false, 740)]
    [InlineData(true, 741)]
    public async Task BothBotsContinueASeededFourSeatGameAfterAGroupBorrow(bool client, int seed)
    {
        var stock = new TestSeat(Life: 12, Deck: Enumerable.Repeat("Mountain", 16).ToArray());
        using var game = new TestGame(stock, stock, stock, seed, dave: stock, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, Bot(seat, (i % 2 == 0) == client, seed + i));
            Put(game, seat, i == 0 ? "Hill Giant" : "Craw Wurm");
        }
        for (var i = 0; i < 8; i++) Put(game, game.Alice, "Mountain");
        var spell = game.Place(game.Alice, "Insurrection", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        game.AddMana(game.Alice, "5RRR");

        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 60).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.True(result.Standing.Rows.Count(row => row.Left is null) <= 1);
        Assert.Single(casts, cast => cast.Spell.Card == spell);
    }
}
