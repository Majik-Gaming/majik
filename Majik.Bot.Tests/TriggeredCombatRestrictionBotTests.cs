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

    // CR 509.1b. The defending bot blocks what it can and never the creature that can't be blocked.
    [Fact]
    public async Task ADefendingBotBlocksOnlyTheOtherAttacker()
    {
        using var game = new TestGame();
        var kappa = (Permanent)game.Place(game.Alice, "Kappa Cannoneer");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var wall = (Permanent)game.Place(game.Bob, "Colossal Dreadmaw");
        await game.EnterAsync(game.Alice, "Sol Ring");
        await game.ResolveAsync();
        var bot = new BotPlayerAgent(game.Bob, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 80));
        var plan = await bot.DeclareBlockersAsync(game.Context(game.Bob), [kappa, bear], [wall]);
        Assert.Same(bear, Assert.Single(plan.Blockers).Attacker);
    }

    // CR 115.1. "Target Detective" may be anyone's; the bot sends its own past.
    [Fact]
    public async Task SendsItsOwnDetectivePast()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island", "Island"]));
        game.SetAgent(game.Alice, new BotPlayerAgent(game.Alice, new BotConfig("Default")));
        var theirs = (Permanent)game.Place(game.Bob, "Private Eye");
        var mine = (Permanent)game.Place(game.Alice, "Private Eye");
        game.AddMana(game.Alice, "2U");
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Divination", Majik.Core.Zones.ZoneType.Hand)));
        await game.ResolveAsync();
        Assert.True(game.Services.Effects.HasRestriction(mine, CombatRestriction.CannotBeBlocked));
        Assert.False(game.Services.Effects.HasRestriction(theirs, CombatRestriction.CannotBeBlocked));
    }
}
