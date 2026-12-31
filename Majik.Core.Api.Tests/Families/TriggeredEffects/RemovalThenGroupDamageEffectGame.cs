using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"destroy target [permanent]. Then ~ deals N damage to each creature" after a trigger: the target is destroyed
/// first, and then the group is read and hit at once (CR 608.2c, 120.4).</summary>
internal sealed partial class RemovalThenGroupDamageEffectGame : FixedGroupDamageEffectGame
{
    [GeneratedRegex(@"^destroy target (?<noun>[^.]+)\. Then (?<damage>~ deals [0-9]+ damage to each .+)$")]
    private static partial Regex Words();

    internal override string Id => "removal-then-group-damage";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ enters", "destroy target noncreature permanent. Then ~ deals 4 damage to each creature");
    internal override bool Aims => true;

    internal override TriggeredWords? Read(string trigger, string effect) =>
        Words().Match(effect) is { Success: true } read && FixedGroupDamageWords.Read(read.Groups["damage"].Value) is not null
            ? new(trigger, "target " + read.Groups["noun"].Value, 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    private protected override string DamageSentence(string words) => Words().Match(words).Groups["damage"].Value;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        Assert.All(named, card => Assert.Equal(firings > 0 ? ZoneType.Graveyard : ZoneType.Battlefield, card.Zone));
        base.Check(game, you, words, named, was, now, firings);
    }
}
