using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 700.8, 608.2h. A life effect can read the same party size as a spell's cost.</summary>
internal sealed partial class PartyLifeEffectGame : TriggeredEffectGame
{
    internal static readonly string[] Members = ["Cabal Evangel", "Triton Shorethief", "Goblin Piker", "Fugitive Wizard"];
    private const string Drain = "each opponent loses X life and you gain X life, where X is the number of creatures in your party";
    internal override string Id => "party-life";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", Drain);

    [GeneratedRegex(@"^you gain (?<amount>\d+) life for each creature in your party$")]
    private static partial Regex Gain();

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect == Drain || Gain().IsMatch(effect) ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        foreach (var member in Members) game.Place(you, member);
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var drain = words.OwnWords == Drain;
        var perMember = drain ? 1 : int.Parse(Gain().Match(words.OwnWords!).Groups["amount"].Value, CultureInfo.InvariantCulture);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var change = game.Players[seat] == you ? perMember : drain ? -1 : 0;
            Assert.Equal(was[seat].Hand.Count, now[seat].Hand.Count);
            Assert.Equal(was[seat].Life + change * Members.Length * firings, now[seat].Life);
        }
    }
}
