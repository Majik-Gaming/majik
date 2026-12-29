using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Quicksand's ability with no legal target does nothing (CR 608.2b). Its printed lines are proved in
/// real games.</summary>
public class QuicksandTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    private Permanent Quicksand()
    {
        var land = (Permanent)NamedCardFactory.Create("Quicksand", _alice);
        land.SetZone(ZoneType.Battlefield);
        return land;
    }

    [Fact]
    public void PumpAbility_NoTarget_NoOp_DoesNotThrow()
    {
        var pump = Quicksand().Abilities.OfType<ActivatedAbility>().Single();
        var resolve = () => pump.Resolve();

        resolve.Should().NotThrow("no chosen target → no-op (CR 608.2b)");
    }

    [Fact]
    public void PumpAbility_NonCreatureTarget_NoOp_DoesNotThrow()
    {
        var land = Quicksand();
        var pump = land.Abilities.OfType<ActivatedAbility>().Single();
        // A non-Creature token chosen (illegal at resolution, CR 608.2b).
        pump.SetChosenTargets(new IReadOnlyList<object>[] { new object[] { land } });

        var resolve = () => pump.Resolve();
        resolve.Should().NotThrow("a non-Creature target makes the ability no-op");
    }

    [Fact]
    public void PumpAbility_TargetOffBattlefield_NoOp_DoesNotThrow()
    {
        var effects = new ContinuousEffectsService();
        var target = new Creature("Grizzly Bears", "{1}{G}", 2, 2)
        {
            ActiveEffects = effects,
        };
        target.SetOwner(_bob);
        target.SetController(_bob);
        target.SetZone(ZoneType.Graveyard); // no longer on the battlefield

        var pump = Quicksand().Abilities.OfType<ActivatedAbility>().Single();
        pump.SetChosenTargets(new IReadOnlyList<object>[] { new object[] { target } });

        var resolve = () => pump.Resolve();
        resolve.Should().NotThrow("an off-battlefield target makes the ability no-op (CR 608.2b)");

        var chars = effects.Compute(target);
        chars.Power.Should().Be(2, "no pump was registered on an illegal target");
        chars.Toughness.Should().Be(2);
    }
}
