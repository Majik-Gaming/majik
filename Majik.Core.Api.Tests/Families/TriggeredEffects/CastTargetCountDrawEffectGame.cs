using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.CastWithTargetsInAGameTests;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CastTargetCountDrawEffectGame : TriggeredEffectGame
{
    internal override string Id => "cast-target-count-draw";
    internal override (string Trigger, string Effect) Example => (Head, Draw);

    // The cast game supplies a spell with one target and watches the draw before the spell resolves (CR 603.2).
    internal override TriggeredWords? Read(string trigger, string effect) =>
        trigger.EndsWith(" spell with one or more targets", StringComparison.Ordinal) && effect == Draw
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, Draws = 1 } : null;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var draws = game.Players[seat] == you ? firings : 0;
            Assert.Equal(was[seat].Library - draws, now[seat].Library);
            Assert.Equal(was[seat].Hand.Count + draws, now[seat].Hand.Count);
            Assert.Equal(was[seat].Life, now[seat].Life);
        }
    }
}
