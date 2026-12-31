using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class RingKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^the Ring tempts you$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();
    internal override string Id => "ring-temptation";
    internal override Regex Printed => Shape();
    internal override IReadOnlyList<string> TriggerWords => ["the Ring tempts you"];

    internal override Action<int> Watch(TestGame game, Player you, FixedKeywordWords words, Permanent? source, Permanent? subject)
    {
        var completed = game.Record<RingTemptedEvent>();
        var start = you.Ring?.TemptCount ?? 0;
        return count =>
        {
            Assert.Equal(count, completed.Count);
            Assert.All(completed, item => Assert.Same(you, item.Player));
            Assert.Equal(start + count, you.Ring?.TemptCount ?? 0);
        };
    }
}
