using Majik.Core.Players;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.CopyTriggeringCastInAGameTests;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CopyTriggeringCastEffectGame : TriggeredEffectGame
{
    internal override string Id => "copy-triggering-cast-or-draw";
    internal override (string Trigger, string Effect) Example => (Head, Instruction);

    // The unqualified ordinal fixture in these games casts spells without targets. The targeted
    // branch is played against the real card in CopyTriggeringCastInAGameTests.
    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect == Instruction ? new(trigger, "~", 0, 0, [], null, 0, [])
            { Own = this, Draws = 1 } : null;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count + (seat == mine ? firings : 0), now[seat].Hand.Count);
            Assert.Equal(was[seat].Life, now[seat].Life);
        }
    }
}
