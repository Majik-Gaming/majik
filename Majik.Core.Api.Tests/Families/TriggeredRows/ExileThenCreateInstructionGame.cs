using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Exile target creature. If you do, create a Gold token" (CR 608.2c): each resolution exiles the aimed creature
/// and leaves its controller one Gold. Declined, neither happens.</summary>
internal sealed class ExileThenCreateInstructionGame : TriggerInstructionGame
{
    private readonly PerGame<Permanent[]> _victims = new();

    internal override string Id => "exile-target-then-create";

    internal override IReadOnlyList<string> Words =>
    [
        "you may exile target creature. If you do, create a Gold token",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        // A noncreature permanent that no trigger may aim at.
        _victims[game] = DestroyTargetInstructionGame.Victims(game, you, head, "exile target creature",
            DestroyTargetInstructionGame.Trinket(game, game.Players.First(seat => seat != you)));

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var victims = _victims[game];
        var gold = Gold(you);
        return times =>
        {
            var made = times * TokenAndCounterMultiplier(you);
            Assert.All(victims.Take(times), victim => Assert.Equal(ZoneType.Exile, victim.Zone));
            Assert.All(victims.Skip(times), victim => Assert.Equal(ZoneType.Battlefield, victim.Zone));
            Assert.Equal(gold + made, Gold(you));
            Assert.All(game.Players.Where(seat => seat != you), seat => Assert.Equal(0, Gold(seat)));
        };
    }

    private static int Gold(Player seat) => seat.Zones.Battlefield.CardsView.Count(card => card.Name == "Gold Token");
}
