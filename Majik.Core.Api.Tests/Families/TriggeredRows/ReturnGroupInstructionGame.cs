using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"return all artifacts to their owners' hands" (CR 400.3, 608.2c): every one the words name goes, each to its
/// owner's hand.</summary>
internal sealed class ReturnGroupInstructionGame : TriggerInstructionGame
{
    private readonly Dictionary<TestGame, (Permanent Yours, Permanent Theirs)> _artifacts = [];

    internal override string Id => "return-group";

    internal override IReadOnlyList<string> Words =>
        ["return all artifacts to their owners' hands", "return each artifact you control to its owner's hand"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        _artifacts[game] = (DestroyTargetInstructionGame.Trinket(game, you),
            DestroyTargetInstructionGame.Trinket(game, Opponents(game, you)[0]));

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var (yours, theirs) = _artifacts[game];
        var everyone = words.Contains("all ", StringComparison.Ordinal);
        var sourceZone = source.Zone;
        // The source can itself be an artifact in the group, even when "you" borrowed it (CR 400.3).
        var returnsSource = sourceZone == ZoneType.Battlefield && source.HasType(CardType.Artifact)
            && (everyone || source.Controller == you);
        return times =>
        {
            Assert.Equal(times > 0 ? ZoneType.Hand : ZoneType.Battlefield, yours.Zone);
            Assert.Equal(times > 0 && everyone ? ZoneType.Hand : ZoneType.Battlefield, theirs.Zone);
            Assert.Equal(times > 0 && returnsSource ? ZoneType.Hand : sourceZone, source.Zone);
            if (times > 0 && returnsSource)
                Assert.Contains(source, source.Owner!.Zones.Hand.GetCards());
        };
    }
}
