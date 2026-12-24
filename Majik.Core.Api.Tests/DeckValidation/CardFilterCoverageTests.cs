using FluentAssertions;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckValidation;

/// <summary>
/// The probe of <c>tools/card-guards.sh</c>. A filtered run leaves <c>&lt;list&gt;.seen</c> beside its list, so the script
/// knows the filter reached the test host, and can name the listed cards the run could not play: those that are not
/// playable, and playable ones whose printed characteristics no proof claims yet (their records say so too, so that is
/// not a failure of a change).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CardFilterCoverageTests
{
    [Fact]
    public void TheFilteredRunReportsTheListedCardsItCannotPlay()
    {
        var filter = CardFilter.Current;
        if (!filter.IsActive)
        {
            string[] cards = ["Forest", "Island"];
            filter.Of(cards, card => card).Should().Equal(cards);
            filter.OfOrFirst(cards, card => card).Should().Equal(cards);
            return;
        }

        var notPlayable = filter.Names.Where(name => !EmbeddedCardRepository.Shared.IsImplemented(name)).ToList();
        var played = CharacteristicsInAGameTests.Claims().Concat(CharacteristicsInAGameTests.NotYet.Keys)
            .ToHashSet(StringComparer.Ordinal);
        var unclaimed = filter.Names.Except(notPlayable).Where(name => !played.Contains(name)).ToList();
        File.WriteAllLines(Environment.GetEnvironmentVariable(CardFilter.Variable) + ".seen",
            [$"listed {filter.Names.Count}",
             .. notPlayable.Select(name => $"not playable: {name}"),
             .. unclaimed.Select(name => $"no line-0 game claims: {name}")]);
    }
}
