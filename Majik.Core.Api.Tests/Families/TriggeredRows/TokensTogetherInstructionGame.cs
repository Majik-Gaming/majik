using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TokensTogetherInstructionGame : TriggerInstructionGame
{
    private const string Mixed = "create a 1/1 white Soldier creature token with vigilance and a Treasure token";
    private const string Three = "create a 1/1 green Snake creature token, a 2/2 green Wolf creature token, and a 3/3 green Elephant creature token";

    internal override string Id => "tokens-together";
    internal override IReadOnlyList<string> Words => [Mixed, Three];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is WatchedEntryEventGame ? WatchedEntryEventGame.TokenEntersAgain(head) : null;

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var moves = game.Record<CardMovedEvent>();
        return count =>
        {
            string[] names = words == Mixed ? ["Soldier Token", "Treasure Token"] : ["Snake Token", "Wolf Token", "Elephant Token"];
            var arrivals = moves.Where(move => move.ToZone == ZoneType.Battlefield && names.Contains(move.ArrivedCard.Name))
                .GroupBy(move => move.Simultaneous).ToArray();
            Assert.Equal(count, arrivals.Length);
            foreach (var arrival in arrivals)
            {
                Assert.NotNull(arrival.Key);
                var cards = arrival.Select(move => Assert.IsAssignableFrom<Permanent>(move.ArrivedCard)).ToArray();
                Assert.Equal(names, cards.Select(card => card.Name));
                Assert.All(cards, card => Assert.Same(you, card.Controller));
                if (words == Mixed)
                {
                    Assert.True(cards[0].HasType(CardType.Creature));
                    Assert.True(cards[1].HasType(CardType.Artifact));
                }
            }
        };
    }
}
