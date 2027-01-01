using System.Text.Json;
using Majik.Core.Api.BotReplay;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Majik.Core.Api.Tests.WholeCards.OwnCardRows("another player casts the card for its keyword price")]
public sealed class SpectacleLinesInAGameTests
{
    /// <summary>Whoever may cast another player's card may pay its other price
    /// (601.3, 118.9a): the keyword speaks to the caster, not to the owner.</summary>
    [Theory]
    [InlineData("Skewer the Critics", "R", AlternativePriceKeyword.Spectacle)]
    [InlineData("Mulldrifter", "2U", AlternativePriceKeyword.Evoke)]
    [InlineData("Endurance", "", AlternativePriceKeyword.Evoke)]
    public async Task AnotherPlayersCardMayBeCastForItsKeywordPrice(string name, string mana, AlternativePriceKeyword price)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest", "Forest", "Forest"]), carol: new(), dave: new());
        game.SetTurn(game.Alice);
        var card = game.Place(game.Bob, name, ZoneType.Exile);
        var pitch = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        using (game.Game.EnterScope()) ExilePlayPermission.Grant(card, game.Alice, PermittedCastPrice.ItsManaCost);
        if (mana.Length > 0) game.AddMana(game.Alice, mana);
        // The owner is an opponent of the caster, and the caster is not one.
        game.Alice.LoseLife(1);
        if (price == AlternativePriceKeyword.Spectacle) Assert.Empty(Offers());
        game.Bob.LoseLife(1);
        game.Script(game.Alice).OtherTargets = _ => [game.Players[2]];

        Assert.True(await game.ActAsync(game.Alice, Assert.Single(Offers())));
        await game.ResolveAsync();

        Assert.Equal((ZoneType.Graveyard, game.Bob), (card.Zone, card.Owner));
        Assert.Contains(card, game.Bob.Zones.Graveyard.GetCards());
        Assert.Equal(name == "Endurance" ? ZoneType.Exile : ZoneType.Hand, pitch.Zone);

        PriorityAction.CastSpell[] Offers() =>
            [.. OfferedPriorityActions.For(game.Context()).OfType<PriorityAction.CastSpell>()
                .Where(cast => ReferenceEquals(cast.Card, card)
                    && cast.AlternativeCost is PrintedAlternativeCost { Spec.Keyword: var keyword } && keyword == price)];
    }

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
