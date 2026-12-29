using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial record InstructionGame
{
    internal bool UntapsSource => IsSourceUntap(Words);

    private static bool IsSourceUntap(string words) =>
        words.StartsWith("untap ", StringComparison.OrdinalIgnoreCase)
        && !words.Contains("target ", StringComparison.Ordinal) && !words.Contains(" and ", StringComparison.Ordinal);

    private static Action<int> WatchUntap(TestGame game, Permanent source)
    {
        var untaps = game.Record<PermanentUntappedEvent>();
        var identity = source.Ref;
        var tapped = source.IsTapped;
        return times =>
        {
            var sameObject = source.IsPresentOnBattlefield && source.Ref == identity;
            var changes = times > 0 && sameObject && tapped;
            Assert.Equal(changes ? 1 : 0, untaps.Count(e => e.Permanent == source));
            if (sameObject) Assert.Equal(tapped && !changes, source.IsTapped);
        };
    }
}
