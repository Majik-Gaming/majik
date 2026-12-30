using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Quicksand's ability with no legal target does nothing (CR 608.2b). Its printed lines are proved in
/// real games.</summary>
public class QuicksandTests
{
    private static ActivatedAbility PumpOf(Card land) => land.Abilities.OfType<ActivatedAbility>().Single();

    [Fact]
    public void PumpAbility_NoTarget_NoOp_DoesNotThrow()
    {
        using var game = new TestGame();
        var pump = PumpOf(game.Place(game.Alice, "Quicksand"));

        var resolve = () => pump.Resolve();

        resolve.Should().NotThrow("no chosen target → no-op (CR 608.2b)");
    }

    [Fact]
    public void PumpAbility_NonCreatureTarget_NoOp_DoesNotThrow()
    {
        using var game = new TestGame();
        var land = game.Place(game.Alice, "Quicksand");
        var pump = PumpOf(land);
        // A non-Creature token chosen (illegal at resolution, CR 608.2b).
        pump.SetChosenTargets(new IReadOnlyList<object>[] { new object[] { land } });

        var resolve = () => pump.Resolve();
        resolve.Should().NotThrow("a non-Creature target makes the ability no-op");
    }

    [Fact]
    public void PumpAbility_TargetOffBattlefield_NoOp_DoesNotThrow()
    {
        using var game = new TestGame();
        var target = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard); // no longer on the battlefield

        var pump = PumpOf(game.Place(game.Alice, "Quicksand"));
        pump.SetChosenTargets(new IReadOnlyList<object>[] { new object[] { target } });

        var resolve = () => pump.Resolve();
        resolve.Should().NotThrow("an off-battlefield target makes the ability no-op (CR 608.2b)");

        var chars = game.Services.Effects.Compute((Creature)target);
        chars.Power.Should().Be(2, "no pump was registered on an illegal target");
        chars.Toughness.Should().Be(2);
    }
}
