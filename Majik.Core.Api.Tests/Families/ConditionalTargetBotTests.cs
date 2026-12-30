using Majik.Bot;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ConditionalTargetBotTests
{
    // CR 115.1, 608.2c. When directed to cast, the bot must still give a legal answer if nothing is blue.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARequiredTargetIsStillChosenWhenNothingMatches(bool client)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var green = game.Place(game.Bob, "Grizzly Bears");
        var blast = game.Place(game.Alice, "Pyroblast", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        game.Script(game.Alice).QueueMode(1);
        IPlayerAgent bot = client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent();
        IReadOnlyList<object>? chosen = null;
        game.Script(game.Alice).OtherTargets = request =>
            chosen = bot.ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();

        Assert.True(await game.CastAsync(game.Alice, blast));
        Assert.Same(green, Assert.Single(chosen!));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, green.Zone);
    }

    // CR 707.10c. A copy can keep its target. Changing it should make the copied instruction useful.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task ACopyAimsAtAnotherMatchingPermanentOrKeepsItsTarget(bool client, bool secondMatch)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var original = game.Place(game.Bob, "Storm Crow");
        var other = secondMatch ? game.Place(game.Bob, "Storm Crow") : null;
        var green = game.Place(game.Bob, "Colossal Dreadmaw");
        var blast = game.Place(game.Alice, "Pyroblast", ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        game.Script(game.Alice).QueueMode(1);
        Assert.True(await game.CastAsync(game.Alice, blast, original));
        var copy = game.Place(game.Alice, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Alice, "RR");
        game.Script(game.Alice).QueueTargets([game.Services.Stack.Top!]);
        IPlayerAgent bot = client ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent();
        IReadOnlyList<object>? chosen = null;
        game.Script(game.Alice).OtherTargets = request =>
            chosen = bot.ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();
        Assert.True(await game.CastAsync(game.Alice, copy));
        await game.ResolveAsync();

        Assert.NotNull(chosen);
        Assert.DoesNotContain(green, chosen);
        Assert.Equal(ZoneType.Graveyard, original.Zone);
        if (other is not null) Assert.Equal(ZoneType.Graveyard, other.Zone);
    }
}
