using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Abilities;
using Majik.Core.Players.Agents;
using Majik.Core.CardData;
using Majik.Core.Decisions;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("public and private looks with take, decline, and no eligible card at two and four seats")]
public sealed class TopTakeGame
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AugursLookTakesOneAndOrdersTheRestPrivately(bool fourSeats)
    {
        using var game = new TestGame(carol: fourSeats ? new() : null, dave: fourSeats ? new() : null);
        var you = game.Alice;
        var land = game.Place(you, "Forest", ZoneType.Library);
        var instant = game.Place(you, "Lightning Bolt", ZoneType.Library);
        var sorcery = game.Place(you, "Divination", ZoneType.Library);
        var outside = game.Place(you, "Preordain", ZoneType.Library);
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var frame = TriggerProductGame.TryFrame("When this creature enters",
            "look at the top three cards of your library. You may reveal an instant or sorcery card from among them "
            + "and put it into your hand. Put the rest on the bottom of your library in any order");
        var definition = CardDefinition.Creature("Fixture Augur", "", 1, 3);
        if (frame is not null) definition.WithAbility(frame);
        var source = (Card)DefinitionBuild.Build(definition.Build(), you);
        game.Place(you, source, ZoneType.Hand);
        game.Script(you).QueueLibraryPick(options =>
        {
            Assert.Equal([instant, sorcery], options);
            return sorcery;
        });
        game.Script(you).QueueChoice(options => options.Reverse().ToArray());

        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, you);
        await game.ResolveAsync();

        Assert.Equal(sorcery, Assert.Single(you.Zones.Hand.CardsView));
        Assert.Equal([outside, instant, land], you.Zones.Library.CardsView);
        var reveal = Assert.Single(reveals);
        Assert.Same(sorcery, reveal.Card);
        Assert.Null(reveal.Viewers);
        Assert.Empty(draws);
    }

    [Theory]
    [InlineData("Grisly Salvage", "{B}{G}", false, true)]
    [InlineData("Grisly Salvage", "{B}{G}", true, true)]
    [InlineData("Peer Through Depths", "{1}{U}", false, false)]
    [InlineData("Peer Through Depths", "{1}{U}", true, false)]
    [InlineData("Ancient Stirrings", "{G}", false, false)]
    [InlineData("Ancient Stirrings", "{G}", true, false)]
    public async Task ASpellMayDeclineEvenWhenItFindsACard(string name, string mana, bool fourSeats, bool publicPrefix)
    {
        using var game = new TestGame(carol: fourSeats ? new() : null, dave: fourSeats ? new() : null);
        var you = game.Alice;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var observer = new TopTakeObserver(game, you, row.OracleText!, decline: true);
        observer.Queue();
        var spell = await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();
        observer.Check();
        Assert.Empty(you.Zones.Hand.CardsView);
        Assert.Equal(publicPrefix ? 6 : 1, you.Zones.Graveyard.Count);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Theory]
    [InlineData("Grisly Salvage", "{B}{G}", "Lightning Bolt", true)]
    [InlineData("Peer Through Depths", "{1}{U}", "Forest", false)]
    [InlineData("Ancient Stirrings", "{G}", "Grizzly Bears", false)]
    public async Task MissingTheKindStillShowsTheShortPrefix(string name, string mana, string miss, bool publicPrefix)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var first = game.Place(you, miss, ZoneType.Library);
        var second = game.Place(you, miss, ZoneType.Library);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var reveals = game.Record<CardRevealedEvent>();
        await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();

        var choice = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<ChooseOne<ICard>>()
            .Where(pick => pick.Context.Reason is DecisionReason.FromRevealed or DecisionReason.LookedAt));
        Assert.Empty(choice.Options);
        Assert.Equal([first, second], choice.Shown);
        Assert.Equal(publicPrefix ? 2 : 0, reveals.Count);
        Assert.Equal(publicPrefix ? 0 : 2, you.Zones.Library.Count);
        Assert.Empty(you.Zones.Hand.CardsView);
        Assert.False(you.HasLost);
    }

    [Fact]
    public async Task AncientStirringsTreatsALandThatProducesColoredManaAsColorless()
    {
        using var game = new TestGame();
        var forest = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.Script(game.Alice).QueueLibraryPick(options => Assert.Single(options));

        await ScenarioKit.Cast(game, game.Alice, "Ancient Stirrings", "{G}");
        await game.ResolveAsync();

        Assert.Equal(forest, Assert.Single(game.Alice.Zones.Hand.CardsView));
    }

    internal static async Task PlayJoined(string name, string printed, Match look, int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var you = game.Alice;
        game.Place(you, "Psychosis Crawler");
        var life = you.LifeTotal;
        var observer = new TopTakeObserver(game, you, look.Value);
        observer.Queue();
        var mana = EmbeddedCardRepository.Shared.GetByName(name)!.ManaCost!;
        await ScenarioKit.Cast(game, you, name, mana);
        await game.ResolveAsync();
        observer.Check();
        var next = printed[(look.Index + look.Length)..].Trim('.', ' ');
        if (next == "You gain 3 life") Assert.Equal(life + 3, you.LifeTotal);
        else if (next == "Create a 1/1 green and white Citizen creature token")
            Assert.Contains(you.Zones.Battlefield.CardsView, card => card.Name == "Citizen");
        else
        {
            Assert.StartsWith("Create a 0/1 colorless Eldrazi Spawn creature token with ", next, StringComparison.Ordinal);
            var token = Assert.Single(you.Zones.Battlefield.CardsView.OfType<Creature>(), card => card.Name == "Eldrazi Spawn");
            Assert.Equal(0, token.Power);
            Assert.Equal(1, token.Toughness);
            var manaAbility = Assert.Single(token.Abilities.OfType<IManaAbility>());
            Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(token, manaAbility)));
            Assert.False(token.IsPresentOnBattlefield);
        }
    }
}
