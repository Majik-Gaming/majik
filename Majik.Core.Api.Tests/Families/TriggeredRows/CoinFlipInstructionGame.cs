using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CoinFlipInstructionGame : TriggerInstructionGame
{
    internal override string Id => "flip-coins";
    internal override IReadOnlyList<string> Words => ["flip a coin"];
    internal override bool IsControllerOnlyInstruction(string words) => true;

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var flips = game.Record<CoinFlippedEvent>();
        return times =>
        {
            Assert.Equal(times, flips.Count);
            Assert.All(flips, flip =>
            {
                Assert.Same(you, flip.Flipper);
                Assert.Equal(CoinFace.Heads, flip.Call);
                Assert.Equal(flip.Call == flip.Face, flip.Won);
            });
        };
    }
}
