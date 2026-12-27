using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(StandingZonePlayFamily.FamilyName)]
public sealed class StandingZonePlayFamilyGames
{
    private static readonly LibraryTopLookFamily Look = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        && StandingZonePlaysInAGameTests.PermissionFrames(card).Any();

    public static IPlaysLine LineGame => CardLineGame.OfCard(StandingZonePlaysInAGameTests.PlayPrintedPermissions,
        canPlay: name => EmbeddedCardRepository.Shared.GetByName(name) is { } card && Selects(card));

    public static TheoryData<string> ReleasedPermissions() => new StandingZonePlayFamily().Cards();

    internal static bool SelectsRevealOnly(CardEntity card) => NamedCardFactory.DeclaredDefinitionOf(card.Name) is not null
        && PrintedLines.Of(card).Where(line => line.Number > 0).ToArray() is [var line]
        && Look.Read(card, line) is { Parameters: "public" };

    public static TheoryData<string> ReleasedReveals()
    {
        var names = Look.PlayedCards().Where(name =>
            EmbeddedCardRepository.Shared.GetByName(name) is { } card && SelectsRevealOnly(card));
        return [.. CardFilter.Current.OfOrFirst(names, name => name)];
    }

    internal static async Task PlayPublicReveal(string name)
    {
        using var game = new TestGame(playersGame: true);
        Table.Count();
        var top = game.Place(game.Alice, "Forest", ZoneType.Library);
        var below = game.Place(game.Alice, "Island", ZoneType.Library);
        Assert.All(game.Players, player => Assert.False(SeatCardView.Of(player, top).MayKnowFace));

        var source = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "12WWUUBBRRGG");
        Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();
        Assert.All(game.Players, player => Assert.True(SeatCardView.Of(player, top).MayKnowFace));
        Assert.All(game.Players, player => Assert.False(SeatCardView.Of(player, below).MayKnowFace));

        game.Place(game.Alice, "Augur of Autumn");
        Assert.All(game.Players, player => Assert.True(SeatCardView.Of(player, top).MayKnowFace));
        game.Leave(source, ZoneType.Graveyard);
        Assert.True(SeatCardView.Of(game.Alice, top).MayKnowFace);
        Assert.All(game.Players.Where(player => player != game.Alice),
            player => Assert.False(SeatCardView.Of(player, top).MayKnowFace));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(ReleasedReveals))]
    public async Task EachWholePublicRevealAppliesAtTwoAndFourSeats(string name)
    {
        await PlayPublicReveal(name);
        using var four = TestGame.AtLeastSeats(4);
        await PlayPublicReveal(name);
    }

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
