using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourcePumpInstructionGame : TriggerInstructionGame
{
    internal override string Id => "source-pump";

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource;

    internal override IReadOnlyList<string> Words => ["this creature gets +2/+1 until end of turn"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        CountedBoostWords.Of(words)?.Arrange(game);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (CountedBoostWords.Of(words) is { } counted) return counted.Change(game, you, source).Watch(source);
        var (power, toughness) = (source.GetEffectivePower(), source.GetEffectiveToughness());
        return times => Assert.Equal((power + 2 * times, toughness + times),
            (source.GetEffectivePower(), source.GetEffectiveToughness()));
    }
}
