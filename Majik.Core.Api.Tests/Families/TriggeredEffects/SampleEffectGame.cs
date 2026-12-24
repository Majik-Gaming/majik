using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The sample a slice copies: words no card prints for "draw a card", which
/// <see cref="TriggeredEffectGameTests"/> plays in a real game.</summary>
internal sealed class SampleEffectGame : TriggeredEffectGame
{
    internal const string Words = "the sample draws one card";

    internal override string Id => "sample";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", Words);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect == Words ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this } : null;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count + (seat == mine ? firings : 0), now[seat].Hand.Count);
            Assert.Equal(was[seat].Life, now[seat].Life);
        }
    }
}
