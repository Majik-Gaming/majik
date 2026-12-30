using System.Text.Json;
using Majik.Core.Api.BotReplay;
using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SpectacleLinesInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SkewerTheCritics_IsOfferedForRedOnlyAfterALifeLoss(bool fourSeats)
    {
        const string name = "Skewer the Critics";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = DefinitionGenerator.GenerateReplacing(row);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra,
            definitions: new Dictionary<string, CardDefinition> { [name] = generated.Card!.Definition });
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "R");
        game.Alice.LoseLife(1);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        Assert.Empty(Offers());

        var opponent = fourSeats ? game.Players[3] : game.Bob;
        Fx.PayLife(opponent, 2);
        opponent.GainLife(2);
        // A second copy is received after the loss. The turn, not the object, holds the history.
        card = game.Place(game.Alice, name, ZoneType.Hand);
        var way = Assert.Single(Offers());
        Assert.Equal(ManaCost.Parse("{R}"), way.ManaCost);
        game.Place(opponent, "Sphere of Resistance");
        Assert.Empty(Offers());
        game.AddMana(game.Alice, "1");
        Assert.Equal(ManaCost.Parse("{1}{R}"), Assert.Single(Offers()).ManaCost);
        game.Script(game.Alice).OtherTargets = _ => [opponent];
        var action = Assert.Single(OfferedPriorityActions.For(game.Context()).OfType<PriorityAction.CastSpell>(),
            cast => ReferenceEquals(cast.Card, card) && cast.AlternativeCost is SpectacleAlternativeCost);
        Assert.Equal(CastOptions.SpectacleId, action.PermissionOfferId);
        var payload = BotDecisionCodec.EncodePriority(action with { PermissionOfferId = null });
        var recorded = JsonSerializer.Deserialize<BotDecisionPayload>(JsonSerializer.Serialize(payload))!;
        var replayed = Assert.IsType<PriorityAction.CastSpell>(BotDecisionCodec.DecodePriority(recorded, game.Context(), game.Alice));
        Assert.Equal(CastOptions.SpectacleId, replayed.PermissionOfferId);
        Assert.True(await game.ActAsync(game.Alice, replayed));
        var life = opponent.LifeTotal;
        await game.ResolveAsync();
        Assert.Equal(life - 3, opponent.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, card.Zone);

        CastOption[] Offers()
        {
            var context = game.Context();
            var dryRun = new OfferDryRun(context, game.Services.Effects);
            return [.. CastOptions.Candidates(game.Alice, context)
                .Where(way => ReferenceEquals(way.Card, card) && way.Id == CastOptions.SpectacleId)
                .Select(dryRun.Offer).OfType<CastOption>()];
        }
    }
}
