using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SourceBoundExileBotBoardsTests
{
    [Theory]
    [InlineData(false, "leader")]
    [InlineData(true, "leader")]
    [InlineData(false, "mana rock")]
    [InlineData(true, "mana rock")]
    [InlineData(false, "pacified")]
    [InlineData(true, "pacified")]
    public async Task BanishingLightUsesOrdinaryRemovalJudgment(bool shipped, string board)
    {
        using var game = board == "leader"
            ? new TestGame(alice: new(Life: 10), bob: new(Life: 30), carol: new(Life: 3), dave: new(Life: 8))
            : new TestGame();
        var flyer = board == "leader"
            ? CardDefinition.Creature("Leader's flyer", "{3}{W}{W}", 5, 5)
            : CardDefinition.Creature("Smaller flyer", "{2}{U}", 3, 3);
        flyer.WithKeyword("Flying");
        var creature = game.Place(game.Bob, DefinitionBuild.Build(flyer.Build(), game.Bob));
        ICard alternative;
        if (board == "pacified")
        {
            alternative = game.Place(game.Bob, "Craw Wurm");
            var pacifism = game.Place(game.Alice, "Pacifism", ZoneType.Hand);
            game.AddMana(game.Alice, "1W");
            Assert.True(await game.CastAsync(game.Alice, pacifism, alternative));
            await game.ResolveAsync();
            Assert.Same(alternative, ((Permanent)pacifism).AttachedTo);
        }
        else
        {
            var controller = board == "leader" ? game.Carol! : game.Bob;
            var rock = board == "leader" ? "Spine of Ish Sah" : "Hedron Archive";
            alternative = game.Place(controller, rock);
        }

        var light = game.Place(game.Alice, "Banishing Light", ZoneType.Hand);
        game.AddMana(game.Alice, "2W");
        Assert.True(await game.CastAsync(game.Alice, light));
        game.SetAgent(game.Alice, shipped
            ? BotSeat.Create(game.Alice, "Default", 1, "heuristic") : new HeuristicBotAgent());
        await game.ResolveAsync();

        var chosen = Assert.Single(new[] { creature, alternative }, card => card.Zone == ZoneType.Exile);
        Assert.Same(board == "pacified" ? alternative : creature, chosen);
    }
}
