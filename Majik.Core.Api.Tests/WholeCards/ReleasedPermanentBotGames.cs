using Majik.Bot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays seeded games with both bots at two and four seats.")]
public sealed class ReleasedPermanentBotGames
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Blightbelly Rat", 2, 17)]
    [InlineData("Blightbelly Rat", 4, 19)]
    [InlineData("Blood Petal Celebrant", 2, 23)]
    [InlineData("Blood Petal Celebrant", 4, 29)]
    [InlineData("Core Prowler", 2, 31)]
    [InlineData("Core Prowler", 4, 37)]
    [InlineData("Burning Sun Cavalry", 2, 41)]
    [InlineData("Burning Sun Cavalry", 4, 43)]
    [InlineData("La'An Noonien-Singh, Security", 2, 47)]
    [InlineData("La'An Noonien-Singh, Security", 4, 53)]
    public async Task BothBotsCastTheCardInASeededGame(string name, int seats, int seed)
    {
        var seat = new TestSeat(Deck: ["Mountain", "Swamp", "Mountain"], Life: 8);
        var multiplayer = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, multiplayer, dave: multiplayer, seed: seed, playersGame: true);
        var hands = new List<Card[]>();
        for (var i = 0; i < seats; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            for (var land = 0; land < 3; land++)
            {
                game.Place(player, "Mountain");
                game.Place(player, "Swamp");
            }
            Card[] hand = [game.Place(player, name, ZoneType.Hand), game.Place(player, name, ZoneType.Hand)];
            Assert.All(hand, card => Assert.True(CardImplementation.IsPlayable(card, out var refusal), refusal));
            hands.Add(hand);
        }

        using var faults = EngineDiagnostics.Collect();
        var casts = game.Record<SpellCastEvent>();
        var played = Assert.IsType<GameDriver.GameResult>(
            await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 40).WaitAsync(HangGuard.Bound));
        Assert.All(hands, hand => Assert.Contains(casts, cast => hand.Contains(cast.Spell.Card)));
        Assert.NotNull(played.Winner);
        Assert.Empty(faults.Faults);
    }
}
