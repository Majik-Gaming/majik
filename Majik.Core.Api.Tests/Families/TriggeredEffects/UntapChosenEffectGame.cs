using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"untap up to five lands" (CR 115.10a, 608.2d): as many tapped lands as the words allow are untapped, chosen as
/// the ability resolves. Every land of every player starts tapped.</summary>
internal sealed partial class UntapChosenEffectGame : TriggeredEffectGame
{
    private static readonly string[] Numbers = ["zero", "one", "two", "three", "four", "five", "six", "seven"];

    [GeneratedRegex(@"^untap up to (?<n>two|three|four|five|six|seven) lands$")]
    private static partial Regex Words();

    internal override string Id => "untap-chosen";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", "untap up to two lands");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        Words().Match(effect) is { Success: true } match
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, Untaps = true, Lands = Array.IndexOf(Numbers, match.Groups["n"].Value) }
            : null;

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        foreach (var land in Lands(game).Where(land => !land.IsTapped)) land.Tap();
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var lands = Lands(game);
        Assert.NotEmpty(lands);
        Assert.Equal(Math.Min(words.Lands, lands.Length), lands.Count(land => !land.IsTapped));
    }

    private static Permanent[] Lands(TestGame game) => [.. game.Players
        .SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>())
        .Where(p => p.HasType(CardType.Land) && p.Zone == ZoneType.Battlefield)];
}
