using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class GraveyardCombatBotsInAGameTests
{
    [Theory]
    [InlineData("Deep-Sea Terror", 7, false)]
    [InlineData("Deep-Sea Terror", 7, true)]
    [InlineData("River Serpent", 5, false)]
    [InlineData("River Serpent", 5, true)]
    public async Task BothBotsAttackOnlyWhenTheGraveyardAllowsIt(string name, int threshold, bool client)
    {
        foreach (var count in new[] { threshold - 1, threshold })
        {
            var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest"], Life: 5);
            using var game = new TestGame(seat with { Life = 20 }, seat, seat, dave: seat);
            foreach (var player in game.Players)
                game.SetAgent(player, client
                    ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 37))
                    : new HeuristicBotAgent());
            var attacker = (Permanent)game.Place(game.Alice, name);
            attacker.ClearSummoningSickness();
            for (var i = 0; i < count; i++) game.Place(game.Alice, "Forest", ZoneType.Graveyard);
            var attacks = game.Record<CreatureAttacksEvent>();

            await game.PlayOnAsync(game.Alice, 5, 5);

            Assert.Equal(count == threshold ? 1 : 0, attacks.Count(attack => ReferenceEquals(attack.Attacker, attacker)));
        }
    }
}
