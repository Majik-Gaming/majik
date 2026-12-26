using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Each player draws a card" or two cards, and "each opponent draws a card" (CR 121.2c): each seat's hand by itself.</summary>
internal sealed class PlayersDrawEffectGame : TriggeredEffectGame
{
    private const string Everyone = "each player draws a card";
    private const string EveryoneTwo = "each player draws two cards";
    private const string Opponents = "each opponent draws a card";

    internal override string Id => "players-draw";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", Everyone);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect is Everyone or EveryoneTwo or Opponents ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    // A card for each seat and each firing, so no one draws from an empty library.
    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        foreach (var seat in game.Players)
            for (var i = 0; i < 6; i++) game.Place(seat, "Forest", ZoneType.Library);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var draws = words.OwnWords != Opponents || seat != mine;
            var cards = words.OwnWords == EveryoneTwo ? 2 : 1;
            Assert.Equal(was[seat].Hand.Count + (draws ? firings * cards : 0), now[seat].Hand.Count);
            Assert.Equal(was[seat].Life, now[seat].Life);
        }
    }
}
