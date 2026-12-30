using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"You may draw a card. If you do, discard a card" and "draw two cards. If you do, discard a card" (CR 118.12,
/// 603.5): your hand, library and graveyard change, and no other seat does.</summary>
internal sealed class DrawIfYouDoDiscardEffectGame : TriggeredEffectGame
{
    private const string May = "you may ";
    private const string One = "draw a card. If you do, discard a card";
    private const string Two = "draw two cards. If you do, discard a card";

    internal override string Id => "draw-if-you-do-discard";

    internal override (string Trigger, string Effect) Example => ("When ~ dies", May + One);

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var may = effect.StartsWith(May, StringComparison.Ordinal);
        return (may ? effect[May.Length..] : effect) is One or Two
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, Optional = may }
            : null;
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        for (var i = 0; i < 6; i++) game.Place(you, "Forest", ZoneType.Library);
    }

    internal override int DrawsFor(TriggeredWords words) =>
        words.OwnWords!.EndsWith(Two, StringComparison.Ordinal) ? 2 : 1;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var drawn = DrawsFor(words) * firings;
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var yours = seat == mine;
            Assert.Equal(was[seat].Life, now[seat].Life);
            Assert.Equal(was[seat].Hand.Count + (yours ? drawn - firings : 0), now[seat].Hand.Count);
            Assert.Equal(was[seat].Library - (yours ? drawn : 0), now[seat].Library);
        }
        // Count arrivals: a token that died earlier in the same window ceases to exist (CR 111.7).
        var arrived = now[mine].Graveyard.ToList();
        foreach (var card in was[mine].Graveyard) arrived.Remove(card);
        Assert.Equal(firings, arrived.Count);
    }
}
