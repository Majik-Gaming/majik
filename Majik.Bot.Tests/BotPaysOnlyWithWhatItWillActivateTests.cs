using FluentAssertions;
using Majik.Core.Api;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>
/// CR 601.2g / 605.3a — a mana ability that sacrifices another permanent, or
/// discards a card, is one a bot does not activate
/// (BotManaPolicy.WillActivate), so it does not propose a cast or
/// activation only such an ability could pay. Real games, the bot deciding
/// everything.
/// </summary>
public sealed class BotPaysOnlyWithWhatItWillActivateTests
{
    private static TestGame Table()
    {
        var game = new TestGame(bob: new(Deck: ["Island", "Island", "Island"]));
        game.Place(game.Alice, "Colossal Dreadmaw", ZoneType.Library);
        game.Place(game.Alice, "Colossal Dreadmaw", ZoneType.Library);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1));
        return game;
    }

    private static async Task<(List<CastReversedEvent> Casts, List<ActivationReversedEvent> Activations)> PlayTurn(TestGame game)
    {
        var casts = game.Record<CastReversedEvent>();
        var activations = game.Record<ActivationReversedEvent>();
        await game.RunTurnAsync(game.Alice);
        return (casts, activations);
    }

    [Fact]
    public async Task OnlyAnAltarCouldPay_TheBotDoesNotProposeTheCast()
    {
        using var game = Table();
        game.Place(game.Alice, "Phyrexian Altar");
        game.Place(game.Alice, "Savannah Lions");
        game.Place(game.Alice, "Savannah Lions");
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        stone.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Savannah Lions").Should().Be(2);
    }

    [Fact]
    public async Task OnlyPhyrexianTowersSacrificeCouldPay_TheBotDoesNotProposeTheCast()
    {
        using var game = Table();
        game.Place(game.Alice, "Phyrexian Tower");
        game.Place(game.Alice, "Savannah Lions");
        var corpse = game.Place(game.Alice, "Walking Corpse", ZoneType.Hand);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        corpse.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task PhyrexianTowersPlainMana_StillPays()
    {
        using var game = Table();
        game.Place(game.Alice, "Phyrexian Tower");
        game.Place(game.Alice, "Wastes");
        game.Place(game.Alice, "Savannah Lions");
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        stone.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task OnlySkirkProspectorCouldPay_TheBotDoesNotProposeItsCommander()
    {
        using var game = new TestGame(format: GameFormat.Commander,
            alice: new(Deck: ["Colossal Dreadmaw", "Colossal Dreadmaw"], Commanders: ["Pashalik Mons"]),
            bob: new(Deck: ["Island", "Island", "Island"], Commanders: ["Krenko, Mob Boss"]));
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1));
        game.Place(game.Alice, "Skirk Prospector");
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Mountain");

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
    }

    [Fact]
    public async Task OnlySkirkProspectorCouldPay_TheBotDoesNotProposeTheFlashback()
    {
        using var game = Table();
        game.Place(game.Alice, "Skirk Prospector");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        var firebolt = game.Place(game.Alice, "Firebolt", ZoneType.Graveyard);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        firebolt.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    public async Task OnlyAnAltarCouldPay_TheBotDoesNotProposeTheActivation()
    {
        using var game = Table();
        game.Place(game.Alice, "Phyrexian Altar");
        game.Place(game.Alice, "Steadfast Unicorn");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Savannah Lions");

        var (_, activations) = await PlayTurn(game);

        activations.Should().BeEmpty();
        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Savannah Lions").Should().Be(4);
    }

    // A creature card that sacrifices itself for mana is not one a bot spends.
    [Fact]
    public async Task OnlyACreatureSacrificingItselfCouldPay_TheBotDoesNotProposeTheCast()
    {
        using var game = Table();
        game.Place(game.Alice, "Wild Cantor");
        game.Place(game.Alice, "Wastes");
        var sentry = game.Place(game.Alice, "Walking Corpse", ZoneType.Hand);

        var (casts, _) = await PlayTurn(game);

        casts.Should().BeEmpty();
        sentry.Zone.Should().Be(ZoneType.Hand);
    }

    // The offer to a person is unchanged: the Altar's mana counts.
    [Fact]
    public void APersonIsStillOfferedTheCastTheAltarPays()
    {
        using var game = new TestGame(bob: new(Deck: ["Island", "Island", "Island"]));
        game.Place(game.Alice, "Phyrexian Altar");
        game.Place(game.Alice, "Savannah Lions");
        game.Place(game.Alice, "Savannah Lions");
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);
        game.SetTurn(game.Alice);

        OfferedPriorityActions.For(game.Context(game.Alice)).OfType<PriorityAction.CastSpell>()
            .Should().Contain(c => c.Card == stone);
    }
}
