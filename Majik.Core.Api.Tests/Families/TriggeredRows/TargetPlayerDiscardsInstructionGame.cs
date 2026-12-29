using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TargetPlayerDiscardsInstructionGame : TriggerInstructionGame
{
    internal override string Id => "target-player-discards";
    internal override IReadOnlyList<string> Words => ["target player discards a card", "target player discards two cards"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var target = Opponents(game, you)[0];
        for (var i = 0; i < 6; i++) game.Place(target, "Forest", ZoneType.Hand);
        game.Script(you).OtherTargets = aim => [aim.LegalCandidates.Single(candidate => ReferenceEquals(candidate, target))];
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var target = Opponents(game, you)[0];
        var before = target.Zones.Hand.Count;
        return times => Assert.Equal(before - times * Count(words), target.Zones.Hand.Count);
    }

    internal static int Count(string words) => Number(words);
}
