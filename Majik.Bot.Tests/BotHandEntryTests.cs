using FluentAssertions;
using Majik.Bot;
using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Both bots put their costliest cards from hand onto the battlefield, one or as many as the words allow, and pay
/// for no entry that has no card.</summary>
public sealed class BotHandEntryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheBotPutsInItsCostliestCardsUpToTheFreeVotes(bool clientBot)
    {
        using var game = new TestGame(carol: new());
        foreach (var player in game.Players)
            game.SetAgent(player, clientBot
                ? new BotPlayerAgent(player, new BotConfig("Default"))
                : new HeuristicBotAgent());
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var giant = game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        var spell = game.Place(game.Alice, "Selvala's Stampede", ZoneType.Hand);
        game.AddMana(game.Alice, "4GG");
        var batches = game.Record<CardsMovedTogetherEvent>();

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        // Two opponents vote free, so two of the three permanent cards go in. The bot may play the land afterwards.
        batches.SelectMany(batch => batch.Moves.Moves)
            .Where(move => move.FromZone == ZoneType.Hand && move.ToZone == ZoneType.Battlefield)
            .Select(move => move.Card).Should().BeEquivalentTo([giant, bears]);
    }

    // The hand is offered with the lesser card first. Akul is judged by the card that goes in, so that card has to go in.
    [Theory]
    [InlineData("Elvish Piper", "G", true)]
    [InlineData("Elvish Piper", "G", false)]
    [InlineData("Akul the Unrepentant", "", true)]
    [InlineData("Akul the Unrepentant", "", false)]
    public async Task TheBotPutsInItsCostliestCard(string source, string mana, bool clientBot)
    {
        using var game = new TestGame(carol: new());
        game.SetAgent(game.Alice, Bot(game.Alice, clientBot));
        game.SetTurn(game.Alice);
        var ability = Ready(game, source, mana);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Raging Goblin");
        var bears = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var best = game.Place(game.Alice, "Emrakul, the Aeons Torn", ZoneType.Hand);

        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        await game.ResolveAsync();

        best.Zone.Should().Be(ZoneType.Battlefield);
        bears.Zone.Should().Be(ZoneType.Hand);
    }

    // CR 602.2 lets a player activate it all the same; a bot pays nothing for an entry its hand has no card for.
    [Theory]
    [InlineData("Quicksilver Amulet", "4", "Grizzly Bears")]
    [InlineData("Didgeridoo", "3", "Hurloon Minotaur")]
    [InlineData("Copper Gnomes", "4", "Sol Ring")]
    [InlineData("Krosan Wayfarer", "", "Forest")]
    [InlineData("Sakura-Tribe Scout", "", "Forest")]
    public async Task TheBotPaysOnlyWhenItsHandHasACardToPutIn(string source, string mana, string card)
    {
        foreach (var seats in new[] { 2, 4 })
        {
            using var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
            game.SetTurn(game.Alice);
            var ability = Ready(game, source, mana);
            game.Place(game.Alice, "Counterspell", ZoneType.Hand);
            game.Place(game.Bob, card, ZoneType.Hand);

            bool Listed() => LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
                .OfType<PriorityAction.ActivateAbility>().Any(action => ReferenceEquals(action.Ability, ability));
            Listed().Should().BeFalse("only another player's hand has such a card");
            foreach (var clientBot in new[] { true, false })
                (await Bot(game.Alice, clientBot).ChoosePriorityActionAsync(game.Context(game.Alice)))
                    .Should().NotBeOfType<PriorityAction.ActivateAbility>();

            game.Place(game.Alice, card, ZoneType.Hand);
            Listed().Should().BeTrue();
        }
    }

    private static IPlayerAgent Bot(Player player, bool clientBot) =>
        clientBot ? new BotPlayerAgent(player, new BotConfig("Default")) : new HeuristicBotAgent();

    private static ActivatedAbility Ready(TestGame game, string source, string mana)
    {
        var permanent = (Permanent)game.Place(game.Alice, source);
        permanent.ClearSummoningSickness();
        game.AddMana(game.Alice, mana);
        return permanent.Abilities.OfType<ActivatedAbility>().Single();
    }
}
