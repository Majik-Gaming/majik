using System.Globalization;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DiscoverInstructionGame : TriggerInstructionGame
{
    internal override string Id => "discover";
    internal override IReadOnlyList<string> Words => ["discover 0", "discover 3", "discover 12"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is SelfEntryEventGame or SelfDeathEventGame or SelfEntryOrAttackEventGame
        || head is "Whenever you draw your second card each turn" or "At the beginning of your end step"
            ? null : "CR 603.2, 701.57: these games cover the source's own events, a numbered draw, and your end step.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        DiscoverEffectGame.Stock(game, you, int.Parse(words.AsSpan("discover ".Length), CultureInfo.InvariantCulture));

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var completed = game.Record<KeywordActionEvent>();
        var amount = int.Parse(words.AsSpan("discover ".Length), CultureInfo.InvariantCulture);
        return times =>
        {
            Assert.Equal(times, completed.Count);
            Assert.All(completed, entry =>
            {
                Assert.Equal(KeywordActionFamilies.Discover, entry.Action);
                Assert.Same(you, entry.Player);
                Assert.Equal(amount, entry.Amount);
                Assert.Equal(ZoneType.Hand, Assert.Single(entry.Objects).Zone);
            });
        };
    }
}
