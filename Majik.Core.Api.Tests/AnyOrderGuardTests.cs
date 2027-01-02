using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Rule 401.4: every playable card that prints "in any order" asks its player for that order. Each has a game in
/// <see cref="AnyOrderInAGameTests"/>, <see cref="ModalSpellInAGameTests"/> or <see cref="FromHand"/>, so a new playable
/// card of this kind fails here until a game shows that it asks. Reminder text is not read: scry and surveil are one path each (Rules 701.22,
/// 701.25). "In a random order" is not this wording.
/// </summary>
[Trait("Category", "Guard")]
public sealed partial class AnyOrderGuardTests
{
    // The cards from a hand onto the top of the library: MoveTogetherInAGameTests, and for Brainstone, Brainsurge and
    // Riverwise Augur OrderedLibraryPicksReleasedInAGameTests.
    private static readonly string[] FromHand =
        ["Brainstone", "Brainstorm", "Brainsurge", "Jace, the Mind Sculptor", "Riverwise Augur"];

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Reminder();

    [Fact]
    [Trait("ReleaseCohort", "check")]
    public void EveryPlayableCardThatSaysInAnyOrder_HasAGameThatIsAsked()
    {
        var unproved = EmbeddedCardRepository.Shared.SearchWithRules()
            .Where(card => card.OracleText is { } text
                && Reminder().Replace(text, "").Contains("in any order", StringComparison.OrdinalIgnoreCase)
                && !ModalSpellInAGameTests.OrdersLibrary(card))
            .Select(card => card.Name)
            .Where(name => !AnyOrderInAGameTests.Rows.ContainsKey(name)
                && !AnyOrderInAGameTests.PrivateTopOrderCards.Contains(name) && !FromHand.Contains(name)
                && !Families.LookAssignmentsObserver.ProvesChosenOrder(name)
                && !LibraryTutorInAGameTests.OrderedSearchCards.Contains(name))
            .OrderBy(name => name, StringComparer.Ordinal);

        unproved.Should().BeEmpty("a card that says \"in any order\" asks its player: add its game to AnyOrderInAGameTests");
    }
}
