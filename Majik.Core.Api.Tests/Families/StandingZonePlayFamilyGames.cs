using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(StandingZonePlayFamily.FamilyName)]
public sealed class StandingZonePlayFamilyGames
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        && StandingZonePlaysInAGameTests.PermissionFrames(card).Any();

    public static IPlaysLine LineGame => CardLineGame.OfCard(StandingZonePlaysInAGameTests.PlayPrintedPermissions,
        canPlay: name => EmbeddedCardRepository.Shared.GetByName(name) is { } card && Selects(card));

    public static TheoryData<string> ReleasedPermissions() => new StandingZonePlayFamily().Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(ReleasedPermissions))]
    public async Task EachWholeDefinitionPlaysItsPermissionsAtTwoAndFourSeats(string name)
    {
        await StandingZonePlaysInAGameTests.PlayPrintedPermissions(name);
        using var four = TestGame.AtLeastSeats(4);
        await StandingZonePlaysInAGameTests.PlayPrintedPermissions(name);
    }
}
