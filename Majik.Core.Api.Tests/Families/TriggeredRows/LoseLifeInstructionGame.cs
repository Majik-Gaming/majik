using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LoseLifeInstructionGame : TriggerInstructionGame
{
    internal override string Id => "lose-life";

    internal override IReadOnlyList<string> Words => ["each opponent loses 1 life", "you lose 2 life"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
        => Life(game, seat => words.StartsWith("you", StringComparison.Ordinal)
            ? seat == you ? -2 : 0
            : seat == you ? 0 : -1);
}
