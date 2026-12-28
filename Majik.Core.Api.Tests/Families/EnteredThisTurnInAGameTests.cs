using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EnteredThisTurnInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CradleTargetsARecentEntrantAndLeavesAnOlderCreatureAlone(int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        var row = EmbeddedCardRepository.Shared.GetByName("Cradle to Grave")!;
        var generated = DefinitionGenerator.Generate(row);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
        var opponent = game.Players[^1];
        var older = (Permanent)game.Place(opponent, "Hill Giant");
        var recent = (Permanent)await game.EnterAsync(opponent, "Grizzly Bears");
        var spell = game.Place(game.Alice, row.Name, ZoneType.Hand);
        game.AddMana(game.Alice, "1B");
        Assert.False(game.Services.TurnState.DidEnterThisTurn(older));
        Assert.True(game.Services.TurnState.DidEnterThisTurn(recent));

        var offered = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, spell, recent));
        Assert.Same(recent, Assert.Single(offered));
        game.Services.Effects.Register(ControlEffects.Gain(recent, game.Alice));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, recent.Zone);
        Assert.Equal(ZoneType.Battlefield, older.Zone);
    }
}
