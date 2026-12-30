using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"you get {E}" (CR 107.14).</summary>
internal sealed partial class GainEnergyEffectGame : TriggeredEffectGame
{
    internal override string Id => "gain-energy";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", "you get {E}{E}");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        Words().IsMatch(effect) ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    // The source's own entry may have given energy already: the firings judged start from none.
    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        foreach (var player in game.Players) player.PayEnergy(player.EnergyCounters);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        // A doubler of counters on permanents leaves a player's energy alone (CR 122.1).
        var gained = (words.OwnWords!.Split("{E}").Length - 1) * firings;
        for (var seat = 0; seat < was.Seats.Count; seat++)
            Assert.Equal(game.Players[seat] == you ? gained : 0, game.Players[seat].EnergyCounters);
    }

    [GeneratedRegex(@"^you get (?:\{E\})+$")]
    private static partial Regex Words();
}
