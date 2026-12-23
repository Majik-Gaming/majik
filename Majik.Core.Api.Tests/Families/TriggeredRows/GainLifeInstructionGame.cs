using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class GainLifeInstructionGame : TriggerInstructionGame
{
    internal override string Id => "gain-life";

    internal override IReadOnlyList<string> Words => ["you gain 3 life"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
        => Life(game, seat => seat == you ? 3 : 0);
}
