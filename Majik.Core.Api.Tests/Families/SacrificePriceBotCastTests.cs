using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("which casts both bots hold because they would not pay the entry price")]
public sealed class SacrificePriceBotCastTests
{
    // CR 118.12a: cast without a price the bot can and will pay, the creature is only lost.
    [Theory]
    [InlineData("Rogue Elephant", "Island", false)]
    [InlineData("Rogue Elephant", "Forest", true)]
    [InlineData("Primeval Force", "Island", false)]
    [InlineData("Primeval Force", "Forest", true)]
    [InlineData("Phyrexian Dreadnought", "Island", false)]
    [InlineData("Phyrexian Dreadnought", "Craw Wurm", false)]
    [InlineData("Phyrexian Dreadnought", "Memnite", true)]
    public async Task BothBotsHoldACreatureTheyWouldNotKeep(string name, string board, bool cast)
    {
        foreach (var clientBot in new[] { false, true })
        {
            var seat = new TestSeat(Deck: ScenarioKit.Library);
            using var game = new TestGame(seat, seat, seat, dave: seat);
            var payer = game.Alice;
            for (var i = 0; i < 6; i++) game.Place(payer, "City of Brass");
            if (board == "Memnite")
                TokenFactory.CreateCopies((Permanent)game.Place(game.Bob, board), payer, 12, game.Services.Zones);
            else
                for (var i = 0; i < 4; i++) game.Place(payer, board);
            var card = game.Place(payer, name, ZoneType.Hand);
            game.SetAgent(payer, clientBot ? BotSeat.Create(payer, "Default", 3, "heuristic") : new HeuristicBotAgent());

            await game.PlayOnAsync(payer, turn: 1, lastTurn: 1);

            Assert.Equal(cast ? ZoneType.Battlefield : ZoneType.Hand, card.Zone);
        }
    }
}
