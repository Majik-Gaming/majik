using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TapSourceInstructionGame : TriggerInstructionGame
{
    internal override string Id => TapSourceRow.Partition;
    internal override IReadOnlyList<string> Words => ["tap this creature", "you may tap this creature"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource;

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = source.IsTapped;
        var bystander = TriggerEventGame.Creature(game, you);
        return times =>
        {
            Assert.Equal(before || times > 0, source.IsTapped);
            Assert.False(bystander.IsTapped);
        };
    }
}
