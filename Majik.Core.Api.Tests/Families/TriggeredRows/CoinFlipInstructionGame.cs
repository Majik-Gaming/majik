using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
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
        // A single product fixture can cause more than one instance of its event.
        for (var i = 0; i < 8; i++) game.Script(you).QueueMode((int)CoinFace.Heads);
        var flips = game.Record<CoinFlippedEvent>();
        var zone = source.Zone;
        return times =>
        {
            Assert.Equal(times, flips.Count);
            Assert.All(flips, flip =>
            {
                Assert.Same(you, flip.Flipper);
                Assert.Equal(CoinFace.Heads, flip.Call);
                Assert.Equal(flip.Call == flip.Face, flip.Won);
            });
            if (words.EndsWith(", sacrifice this creature", StringComparison.Ordinal))
                Assert.Equal(zone == ZoneType.Battlefield && flips.Any(flip => flip.Won == false)
                    ? ZoneType.Graveyard : zone, source.Zone);
        };
    }
}
