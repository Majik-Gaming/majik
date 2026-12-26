using FluentAssertions;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckValidation;

/// <summary>
/// The probe of <c>tools/card-guards.sh</c>. A filtered run leaves <c>&lt;list&gt;.seen</c> beside its list, so the script
/// knows the filter reached the test host, and names the listed cards that are not playable. Every playable listed card
/// must be one a line-0 game claims, so no card of the list passes unplayed.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CardFilterCoverageTests
{
    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ExpectsContainedFault] // asking about a card with an unpayable flashback cost reports it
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

        var notPlayable = filter.Names.Where(name => !CardImplementation.IsPlayable(name, out _)).ToList();
        var played = CharacteristicsInAGameTests.Claims().Concat(CharacteristicsInAGameTests.NotYet.Keys)
            .ToHashSet(StringComparer.Ordinal);
        filter.Names.Except(notPlayable).Where(name => !played.Contains(name)).Should().BeEmpty(
            "a playable card's printed characteristics are proved in a real game");
        File.WriteAllLines(Environment.GetEnvironmentVariable(CardFilter.Variable) + ".seen",
            [$"listed {filter.Names.Count}",
             .. notPlayable.Select(name => $"not playable: {name}")]);
    }
}
