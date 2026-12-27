using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ActivatedRevealDamageThreeSeatTests
{
    private const string Alexander = "Alexander, Ship's Fool";

    [Fact]
    [ThreeSeatProof(Alexander, 2, OpponentWordings.EachPlayer)]
    [ThreeSeatProof(Alexander, 2, OpponentWordings.AnOpponent)]
    public async Task EachSeatDrawsAndEitherOpponentCanTakeTheOneHit()
    {
        var recipients = new HashSet<string>();
        for (var seed = 1; seed <= 4; seed++)
        {
            using var game = new TestGame(new(Deck: ["Forest"]), new(Deck: ["Grizzly Bears"]),
                new(Deck: ["Air Elemental"]), seed: seed);
            game.SetTurn(game.Carol);
            var source = (Permanent)game.Place(game.Alice, Alexander);
            var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
            var draws = game.Record<CardDrawnEvent>();
            var hits = game.Record<DamageDealtEvent>();

            Assert.Empty(ability.TargetRequests);
            Assert.True(await game.ActivateAsync(game.Alice, ability));
            await game.ResolveAsync();

            Assert.Equal(new[] { game.Carol, game.Alice, game.Bob }, draws.Select(draw => draw.Player));
            var hit = Assert.Single(hits);
            var recipient = game.Players[1 + new System.Random(seed).Next(2)];
            Assert.Same(recipient, hit.TargetPlayer);
            Assert.Equal(5, hit.Amount);
            recipients.Add(recipient.Name);
        }
        Assert.Equal(2, recipients.Count);
    }
}
