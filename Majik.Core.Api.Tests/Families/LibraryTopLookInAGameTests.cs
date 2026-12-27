using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[PlaysFamily(LibraryTopLookFamily.FamilyName)]
public sealed class LibraryTopLookInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => ThundermaneInAGameTests.Selects(card)
        || StandingZonePlayFamilyGames.Selects(card) || StandingZonePlayFamilyGames.SelectsRevealOnly(card);

    public static IPlaysLine LineGame => new CardLineGame(PlayLook);

    private static async Task PlayLook(string name, IReadOnlyList<FoundLine> lines)
    {
        using var game = new TestGame(playersGame: true);
        Table.Count();
        if (EmbeddedCardRepository.Shared.GetByName(name)?.Power == "*")
            game.Place(game.Alice, "Plains");

        var top = game.Place(game.Alice, "Forest", ZoneType.Library);
        var below = game.Place(game.Alice, "Island", ZoneType.Library);
        Assert.False(SeatCardView.Of(game.Alice, top).MayKnowFace);

        var source = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "12WWUUBBRRGG");
        Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();

        var publicReveal = lines.Any(line => line.Parameters == "public");
        foreach (var player in game.Players)
        {
            Assert.Equal(publicReveal || player == game.Alice, SeatCardView.Of(player, top).MayKnowFace);
            Assert.False(SeatCardView.Of(player, below).MayKnowFace);
        }
    }
}
