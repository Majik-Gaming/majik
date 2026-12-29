using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Games for Evolution Sage (War of the Spark, {2}{G}).
///
/// Oracle:
///   "Landfall — Whenever a land you control enters, proliferate."
///
/// Covers:
/// - Identity (Creature — Elf Druid, 3/2, {2}{G}, Green, owner / controller).
/// - <see cref="NamedCardFactory"/> dispatch.
/// - Landfall trigger attached (CR 603.1 / 603.6a / 702.142), no target
///   (proliferate self-selects, CR 701.27).
/// - A land entering under the controller's control queues the trigger; on
///   resolve it proliferates every controller-side permanent that already has
///   a counter (CR 701.27).
/// - Trigger does NOT fire when a land enters under the opponent's control.
/// </summary>
[Trait("Color", "G")]
public class EvolutionSageFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void EvolutionSage_Identity_CreatureElfDruid_3_2_Green2G()
    {
        var sage = (Creature)NamedCardFactory.Create("Evolution Sage", _alice);

        sage.Name.Should().Be("Evolution Sage");
        sage.HasType(CardType.Creature).Should().BeTrue();
        sage.ManaCost.Should().Be("{2}{G}");
        sage.ManaCostValue.TotalValue.Should().Be(3);
        CardColors.GetColors(sage).Should().Contain(ManaColor.Green);
        sage.Power.Should().Be(3);
        sage.Toughness.Should().Be(2);
        sage.Subtypes.Should().Contain(CardSubtype.Elf);
        sage.Subtypes.Should().Contain(CardSubtype.Druid);
        sage.Owner.Should().BeSameAs(_alice);
        sage.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatch_ReturnsCreature()
    {
        var card = NamedCardFactory.Create("Evolution Sage", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Evolution Sage");
        card.HasType(CardType.Creature).Should().BeTrue();
    }

    [Fact]
    public void EvolutionSage_LandfallTrigger_NoTarget()
    {
        var sage = (Creature)NamedCardFactory.Create("Evolution Sage", _alice);

        var trigger = sage.Abilities.OfType<TriggeredAbility>().Should().ContainSingle().Subject;
        trigger.Source.Should().BeSameAs(sage);
        trigger.Controller.Should().BeSameAs(_alice);
        trigger.ActiveZones.Should().Contain(ZoneType.Battlefield);
        trigger.TargetRequests.Should().BeEmpty(
            "proliferate self-selects its permanent/player set — nothing to target (CR 701.27)");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LandfallSeesOnlyTheControllersLand(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Alice, "Evolution Sage");
        var counted = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        counted.Counters.Add(CounterType.PlusOnePlusOne);

        await game.EnterAsync(game.Bob, "Swamp");
        await game.ResolveAsync();
        counted.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);

        game.Script(game.Alice).QueueChoice(options => options);
        await game.EnterAsync(game.Alice, "Forest");
        await game.ResolveAsync();
        counted.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }
}
