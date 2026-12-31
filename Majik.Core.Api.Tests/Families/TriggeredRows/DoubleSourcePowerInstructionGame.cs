using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DoubleSourcePowerInstructionGame : TriggerInstructionGame
{
    internal override string Id => "double-source-power";
    internal override IReadOnlyList<string> Words => ["double this creature's power until end of turn"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource;

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var power = source.GetEffectivePower();
        var toughness = source.GetEffectiveToughness();
        return resolutions =>
        {
            if (!source.IsPresentOnBattlefield) return;
            Assert.Equal(power * (1 << resolutions), source.GetEffectivePower());
            Assert.Equal(toughness, source.GetEffectiveToughness());
        };
    }
}
