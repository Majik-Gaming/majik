using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceKeywordsInstructionGame : TriggerInstructionGame
{
    internal override string Id => "source-keywords";

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource;

    internal override IReadOnlyList<string> Words => ["this creature gains flying until end of turn"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var keyword = words["this creature gains ".Length..^" until end of turn".Length];
        Assert.False(CombatAbilities.HasKeyword(source, keyword));
        return _ => Assert.True(CombatAbilities.HasKeyword(source, keyword));
    }
}
