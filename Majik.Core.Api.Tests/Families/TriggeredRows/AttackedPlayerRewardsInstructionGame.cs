using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttackedPlayerRewardsInstructionGame : TriggerInstructionGame
{
    internal const string Gold = "create a Gold token";
    internal const string Zombie = "create a 2/2 black Zombie creature token";
    internal const string Repeat = ". Each opponent attacking that player does the same";

    internal override string Id => "attacked-player-rewards";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is not EnchantedPlayerAttackedEventGame ? "CR 508.6: the effect needs the directly attacked player to find their attackers." : null;
    internal override IReadOnlyList<string> Words => [Gold + Repeat, Zombie + Repeat];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var name = words.StartsWith(Gold, StringComparison.Ordinal) ? "Gold Token" : "Zombie Token";
        var before = game.Players.ToDictionary(seat => seat, Count);
        return times =>
        {
            // The product event game has the ability's controller attack.
            foreach (var seat in game.Players)
                Assert.Equal(seat == you ? times : 0, Count(seat) - before[seat]);
        };

        int Count(Player seat) => seat.Zones.Battlefield.CardsView.Count(card =>
            card is Permanent { IsToken: true } token && token.Name == name);
    }
}
