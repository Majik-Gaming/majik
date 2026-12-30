using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class SourcePumpInstructionGame : TriggerInstructionGame
{
    internal override string Id => "source-pump";

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource;

    internal override IReadOnlyList<string> Words => ["this creature gets +2/+1 until end of turn"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        CountedBoostWords.Of(words)?.Arrange(game);

    [GeneratedRegex(@" gets ([+-]\d+)/([+-]\d+) until end of turn$")]
    private static partial Regex FixedBoost();

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        // CR 400.7: if the source left while the firing waited, it is no longer the permanent to change.
        var stays = source.IsPresentOnBattlefield;
        if (CountedBoostWords.Of(words) is { } counted)
        {
            var check = counted.Change(game, you, source).Watch(source);
            return times => check(stays ? times : 0);
        }
        var boost = FixedBoost().Match(words);
        Assert.True(boost.Success, words);
        var extraPower = int.Parse(boost.Groups[1].Value, CultureInfo.InvariantCulture);
        var extraToughness = int.Parse(boost.Groups[2].Value, CultureInfo.InvariantCulture);
        var (power, toughness) = (source.GetEffectivePower(), source.GetEffectiveToughness());
        return times =>
        {
            var pumps = stays ? times : 0;
            Assert.Equal((power + extraPower * pumps, toughness + extraToughness * pumps),
                (source.GetEffectivePower(), source.GetEffectiveToughness()));
        };
    }
}
