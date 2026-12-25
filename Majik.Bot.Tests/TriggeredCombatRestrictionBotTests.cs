using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class TriggeredCombatRestrictionBotTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SendsTheCannoneerPastLargerBlockers(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var kappa = (Permanent)game.Place(game.Alice, "Kappa Cannoneer");
        kappa.ClearSummoningSickness();
        foreach (var foe in game.Players.Skip(1)) game.Place(foe, "Colossal Dreadmaw");
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 80));
        var request = new AttackRequest(game.Alice, [kappa], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        await game.EnterAsync(game.Alice, "Sol Ring");
        await game.ResolveAsync();
        var attack = await bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), [kappa]);
        Assert.Null(request.Check(attack));
        Assert.Same(kappa, Assert.Single(attack.Attackers).Attacker);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeniesTheBestOpposingBlocker(bool client)
    {
        using var game = new TestGame();
        game.SetAgent(game.Alice, client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent());
        var mine = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        var small = (Permanent)game.Place(game.Bob, "Memnite");
        var big = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.Place(game.Alice, "Goblin Battle Jester");
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Raging Goblin", Majik.Core.Zones.ZoneType.Hand)));
        await game.ResolveAsync();
        Assert.True(game.Services.Effects.HasRestriction(big, CombatRestriction.CannotBlock));
        Assert.False(game.Services.Effects.HasRestriction(small, CombatRestriction.CannotBlock));
        Assert.False(game.Services.Effects.HasRestriction(mine, CombatRestriction.CannotBlock));
    }
}
