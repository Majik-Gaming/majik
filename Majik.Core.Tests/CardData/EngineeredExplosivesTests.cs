using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Engineered Explosives enters with a charge counter for each colour of mana spent to cast it, as a
/// replacement and no enters trigger (CR 702.44a, 614.1c). Its sweep is CounterSweepInAGameTests'.</summary>
public class EngineeredExplosivesTests
{
    [Fact]
    public async Task EngineeredExplosives_Sunburst_EntersWithAChargeCounterPerColourSpent()
    {
        using var game = new TestGame();
        var ee = (Artifact)game.Place(game.Alice, "Engineered Explosives", ZoneType.Hand);
        game.AddMana(game.Alice, "WU");
        game.Script(game.Alice).QueueX(2);

        (await game.CastAsync(game.Alice, ee)).Should().BeTrue();
        await game.ResolveAsync();

        ee.Counters.Count(CounterType.Charge).Should().Be(2,
            "Sunburst: a charge counter for each colour of mana spent to cast it, as it enters (CR 702.44a, 614.1c)");
        ee.Abilities.OfType<TriggeredAbility>().Should().BeEmpty("#4050: no enters trigger");
    }
}
