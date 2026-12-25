using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"you become the monarch" (CR 726.3).</summary>
internal sealed class BecomeMonarchInstructionGame : TriggerInstructionGame
{
    internal override string Id => "become-monarch";

    internal override IReadOnlyList<string> Words => ["you become the monarch"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        Assert.Null(game.Game.Monarch);
        return times => Assert.Same(times > 0 ? you : null, game.Game.Monarch);
    }
}
