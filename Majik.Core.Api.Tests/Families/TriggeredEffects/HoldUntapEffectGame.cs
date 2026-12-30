using System.Text.RegularExpressions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"... doesn't untap during its controller's next untap step", with or without "tap it" first: every permanent the
/// words name is held, and tapped where they tap it (CR 701.26a, 502.3, 608.2b). The games assert that every other permanent
/// is as it was.</summary>
internal sealed partial class HoldUntapEffectGame : TriggeredEffectGame
{
    private const string Targets = "(?:another |two |two other |up to one |up to one other |up to two |up to three )?target [^.]+?";

    [GeneratedRegex("^(?:tap (?<tapped>" + Targets + @"|that creature)(?:\. (?:That (?:creature|land|permanent)|It|Those (?:creatures|lands|permanents))| and (?:it|they)) "
        + "|(?<held>" + Targets + @"|that creature) |(?<self>it) )(?:doesn't|don't) untap during (?:its|their) controller's next untap step$")]
    private static partial Regex Words();

    internal override string Id => "hold-untap";

    internal override bool Aims => true;

    internal override (string Trigger, string Effect) Example => ("Whenever ~ attacks",
        "it doesn't untap during its controller's next untap step");

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        if (Words().Match(effect) is not { Success: true } match) return null;
        var tapped = match.Groups["tapped"];
        var subject = tapped.Success ? tapped.Value : match.Groups["held"].Success ? match.Groups["held"].Value : "~";
        return new(trigger, subject, 0, 0, [], null, 0, []) { Own = this, OwnWords = effect };
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var here = named.Where(p => p.Zone == ZoneType.Battlefield).ToArray();
        Assert.All(here, p => Assert.True(UntapStepRestrictions.ShouldSkipUntap(p, p.Controller!), p.Name));
        if (words.OwnWords!.StartsWith("tap ", StringComparison.Ordinal)) Assert.All(here, p => Assert.True(p.IsTapped, p.Name));
    }
}
