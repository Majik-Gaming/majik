using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"That player loses N life" and "they lose N life" after a draw (CR 119.3, 603.2): the player who drew, and no
/// other seat.</summary>
internal sealed partial class ThatPlayerLosesEffectGame : TriggeredEffectGame
{
    // The last player other than "you" who drew, in each game.
    private static readonly ConditionalWeakTable<TestGame, Player[]> Drawers = [];

    [GeneratedRegex(@"^(?:that player loses|they lose) (?<n>\d+) life$")]
    private static partial Regex Words();

    internal override string Id => "that-player-loses";

    internal override (string Trigger, string Effect) Example => ("Whenever an opponent draws a card", "they lose 2 life");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        Words().IsMatch(effect) ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var drawer = Drawers.GetValue(game, static _ => new Player[1]);
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (e.Player != you) drawer[0] = e.Player;
        });
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        var amount = int.Parse(Words().Match(words.OwnWords!).Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(Drawers.TryGetValue(game, out var drawer) && drawer[0] is not null, "an opponent drew");
        var theirs = game.Players.ToList().IndexOf(drawer![0]);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
            Assert.Equal(was[seat].Life - (seat == theirs ? firings * amount : 0), now[seat].Life);
        }
    }
}
