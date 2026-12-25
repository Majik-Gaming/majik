using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Scry N" and "surveil N" in the whole-card games of a triggered line (CR 701.22, 701.25). The scripted answer is
/// the default: scry puts every card looked at on the bottom, surveil in the graveyard.</summary>
internal sealed class LibraryLookEffectGame : TriggeredEffectGame
{
    private static readonly Regex Words = new(@"^(?<verb>scry|surveil) (?<n>\d+)$", RegexOptions.CultureInvariant);

    internal override string Id => "library-look";

    internal override (string Trigger, string Effect) Example => ("Whenever ~ attacks", "surveil 1");

    internal override TriggeredWords? Read(string trigger, string effect) => Words.IsMatch(effect)
        // Looks: a scry that keeps the library's size is seen only by the action itself.
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, Looks = [effect] }
        : null;

    // CR 604.3: a size counted from a graveyard moves as surveil fills it.
    internal override bool ChangesUnnamed(Permanent permanent) =>
        EmbeddedCardRepository.Shared.GetByName(permanent.Name)?.OracleText?.Contains("in your graveyard", StringComparison.Ordinal) == true;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        var match = Words.Match(words.OwnWords!);
        var count = int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture);
        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            var binned = seat == mine && match.Groups["verb"].Value == "surveil"
                ? Math.Min(count * firings, was[seat].Library) : 0;
            Assert.Equal(was[seat].Library - binned, now[seat].Library);
            // Counted as what was added: a token that died leaves the graveyard by itself (CR 111.7).
            var added = now[seat].Graveyard.ToList();
            foreach (var name in was[seat].Graveyard) added.Remove(name);
            Assert.Equal(binned, added.Count);
        }
        SameSeats(was, now);
    }
}
