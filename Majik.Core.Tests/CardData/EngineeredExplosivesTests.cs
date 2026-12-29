using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Tests.Helpers;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Engineered Explosives enters with a charge counter for each colour of mana spent to cast it, as a
/// replacement and no enters trigger (CR 702.44a, 614.1c). Its sweep is CounterSweepInAGameTests'.</summary>
public class EngineeredExplosivesTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    [Fact]
    public void EngineeredExplosives_Sunburst_EntersWithAChargeCounterPerColourSpent()
    {
        var ee = EntersWithCountersHarness.Enter((Artifact)_game.Game.CreateCard(_alice, "Engineered Explosives"),
            cast: c => c.SetPendingCastColors(new[] { ManaColor.White, ManaColor.Blue }));

        ee.Counters.Count(CounterType.Charge).Should().Be(2,
            "Sunburst: a charge counter for each colour of mana spent to cast it, as it enters (CR 702.44a, 614.1c)");
        ee.Abilities.OfType<TriggeredAbility>().Should().BeEmpty("#4050: no enters trigger");
    }
}
