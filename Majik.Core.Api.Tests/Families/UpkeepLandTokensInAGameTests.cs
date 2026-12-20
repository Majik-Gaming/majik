using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class UpkeepLandTokensInAGameTests
{
    private const string Outcast = "Dragonmaster Outcast";
    private const string Commander = "Lathliss, Dragon Queen";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ThePrintedCardIsAdmittedAndMakesDragonsForItsController(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Outcast], repo, seats).Should().BeEmpty();
        DeckCheck.Problems([new(Commander, 1, IsCommander: true), new(Outcast, 1), new("Mountain", 98)], [],
            GameFormat.Commander, repo, seats).Should().BeEmpty();

        var seat = new TestSeat(Commanders: [Commander]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = seats == 4 ? game.Players[3] : game.Alice;
        var foe = game.Players.First(player => player != you);
        var outcast = (Permanent)game.Place(you, Outcast, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "R");
        (await game.CastAsync(you, outcast)).Should().BeTrue();
        await game.ResolveAsync();
        outcast.Zone.Should().Be(ZoneType.Battlefield);

        var dragon = new TriggeredCreatureToken(5, 5, ManaColor.Red, CardSubtype.Dragon, Flying: true);
        await TriggeredUpkeepIf.VerifyLandToken(game, you, foe, outcast, 6, dragon, sourceLeaves: false);
    }
}
