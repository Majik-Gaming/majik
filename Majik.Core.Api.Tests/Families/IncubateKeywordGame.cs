using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class IncubateKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^incubate (?<count>[0-9]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "incubate";
    internal override Regex Printed => Shape();
    internal override IReadOnlyList<string> TriggerWords => ["incubate 4"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is WatchedEntryEventGame && head.Contains("token", StringComparison.Ordinal)
            && !head.Contains("nontoken", StringComparison.Ordinal)
            ? "CR 104.4b, 701.53a: the watched token would see its own Incubator enter."
            : null;

    /// <summary>The receipt of each firing, and an Incubator with the counters for it (CR 701.53a).</summary>
    internal override Action<int> Watch(TestGame game, Player you, FixedKeywordWords words, Permanent? source, Permanent? subject)
    {
        IEnumerable<Permanent> Incubators() => game.Players
            .SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Where(card => card.IsToken && card.Name == "Incubator Token");
        var before = Incubators().ToHashSet();
        var receipts = base.Watch(game, you, words, source, subject);
        return times =>
        {
            receipts(times);
            var made = Incubators().Where(token => !before.Contains(token)).ToArray();
            Assert.Equal(times, made.Length);
            Assert.All(made, token =>
            {
                Assert.Same(you, token.Controller);
                Assert.Equal(words.Count, token.Counters.Count(CounterType.PlusOnePlusOne));
            });
        };
    }
}
