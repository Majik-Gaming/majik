using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourcePumpAndKeywordsInstructionGame : TriggerInstructionGame
{
    internal override string Id => "source-pump-and-keywords";

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource;

    internal override IReadOnlyList<string> Words => ["this creature gets +1/+1 and gains trample until end of turn"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var (power, toughness) = (source.GetEffectivePower(), source.GetEffectiveToughness());
        Assert.False(CombatAbilities.HasKeyword(source, "Trample"));
        return times =>
        {
            Assert.Equal((power + times, toughness + times), (source.GetEffectivePower(), source.GetEffectiveToughness()));
            Assert.True(CombatAbilities.HasKeyword(source, "Trample"));
        };
    }
}
