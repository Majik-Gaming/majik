using System.Text.RegularExpressions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"tap target ..." and "untap target ...": every chosen permanent changes (CR 701.26, 608.2b). The games assert
/// that every other permanent is as it was.</summary>
internal sealed partial class TapEffectGame : TriggeredEffectGame
{
    [GeneratedRegex(@"^(?<may>you may )?(?<verb>tap|untap) (?<subject>(?:another |two |two other |up to one |up to one other |up to two |up to three )?target [^.]+)$")]
    private static partial Regex Words();

    internal override string Id => "tap";

    internal override bool Aims => true;

    internal override (string Trigger, string Effect) Example => ("When ~ enters", "tap target creature");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        !effect.Contains(" untap during ", StringComparison.Ordinal) && PermanentRiderObservation.Read(effect) is null
        && Words().Match(effect) is { Success: true } match
            ? new(trigger, match.Groups["subject"].Value, 0, 0, [], null, 0, []) { Own = this, Untaps = match.Groups["verb"].Value == "untap", Optional = match.Groups["may"].Success }
            : null;

    // A permanent to be untapped is tapped before the ability resolves.
    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        foreach (var permanent in named)
            if (words.Untaps && !permanent.IsTapped) permanent.Tap();
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        Assert.All(named.Where(p => p.Zone == ZoneType.Battlefield), p => Assert.Equal(!words.Untaps, p.IsTapped));
    }
}
