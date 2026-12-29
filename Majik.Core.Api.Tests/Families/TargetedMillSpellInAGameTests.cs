using FluentAssertions;
using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[OwnCardRows("the games check offered targets, short libraries, a player leaving, and both bots' choices")]
public sealed class TargetedMillSpellInAGameTests
{
    public static TheoryData<string, string, bool> MillSpells() => new()
    {
        { "Brain Freeze", "1U", false },
        { "Glimpse the Unthinkable", "UB", false },
        { "Mind Sculpt", "1U", true },
        { "Thought Scour", "U", false },
        { "Tome Scour", "U", false },
    };

    [Theory]
    [MemberData(nameof(MillSpells))]
    public async Task TheNamedPlayersAreOfferedAndAShortLibraryIsMilled(string name, string mana, bool onlyOpponents)
    {
        var seat = new TestSeat(Deck: ["Wastes"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var target = game.Bob;
        var remaining = target.Zones.Library.GetCards().Should().ContainSingle().Which;
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var resolve = SpellDefinitionResolverFactory.Create(EmbeddedCardRepository.Shared, game.Services)!;
        var printed = resolve(card, game.Alice, game.Services.Stack)!;
        printed.Modes.Should().BeEmpty();
        printed.HasVariableX.Should().BeFalse();
        var request = printed.TargetRequests.Should().ContainSingle().Which;
        request.Description.Should().Be(onlyOpponents ? "target opponent" : "target player");
        (request.MinTargets, request.MaxTargets).Should().Be((1, 1));

        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, card, target)).Should().BeTrue();
        var offered = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Which;
        offered.LegalCandidates.Should().BeEquivalentTo(onlyOpponents ? game.Players.Skip(1) : game.Players);
        await game.ResolveAsync();

        // CR 701.17b, 704.5b. Milling a short library moves the remaining cards and does not lose the game.
        target.Zones.Library.GetCards().Should().BeEmpty();
        target.Zones.Graveyard.GetCards().Should().ContainSingle().Which.Should().BeSameAs(remaining);
        target.HasLost.Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(MillSpells))]
    public async Task LosingTheTargetStopsEveryParagraph(string name, string mana, bool _)
    {
        var seat = new TestSeat(Deck: ["Wastes", "Wastes", "Wastes"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var actions = game.Record<KeywordActionEvent>();
        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, card, game.Bob)).Should().BeTrue();
        // CR 608.2b, 800.4a. Losing the only target also prevents Thought Scour's draw.
        game.Game.Leave(game.Bob, LeaveReason.Conceded);
        await game.ResolveAsync();
        actions.Should().BeEmpty();
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Alice.Zones.Library.GetCards().Should().HaveCount(3);
        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Tome Scour", true)]
    [InlineData("Thought Scour", true)]
    [InlineData("Tome Scour", false)]
    [InlineData("Thought Scour", false)]
    public async Task TheBotsPointTheMillAtAnOpponent(string name, bool client)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Wastes", 12).ToArray());
        using var game = new TestGame(seat, seat, seat, dave: seat);
        IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Default", seed: 1) : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var actions = game.Record<KeywordActionEvent>();
        game.AddMana(game.Alice, "U");

        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
        await game.ResolveAsync();

        actions.Should().ContainSingle(evt => evt.Action == KeywordActionFamilies.Mill)
            .Which.Player.Should().NotBeSameAs(game.Alice);
    }

    /// <summary>Milling the last card loses nobody the game (CR 701.17b, 704.5b), so a short library doesn't change whom
    /// a bot names.</summary>
    [Theory]
    [InlineData("Tome Scour", true)]
    [InlineData("Thought Scour", true)]
    [InlineData("Tome Scour", false)]
    [InlineData("Thought Scour", false)]
    public async Task ABotDoesNotTakeMillingAShortLibraryForAWin(string name, bool client)
    {
        Assert.Equal(await Named(carolsLibrary: 12), await Named(carolsLibrary: 1));

        async Task<string> Named(int carolsLibrary)
        {
            static TestSeat Seat(int cards) => new(Deck: Enumerable.Repeat("Wastes", cards).ToArray());
            using var game = new TestGame(Seat(12), Seat(12), Seat(carolsLibrary), dave: Seat(12));
            IPlayerAgent bot = client ? BotSeat.Create(game.Alice, "Default", seed: 1) : new HeuristicBotAgent();
            game.SetAgent(game.Alice, bot);
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            var actions = game.Record<KeywordActionEvent>();
            game.AddMana(game.Alice, "U");
            Assert.True(await game.CastAsync(game.Alice, card));
            await game.ResolveAsync();
            return Assert.Single(actions, evt => evt.Action == KeywordActionFamilies.Mill).Player.Name;
        }
    }
}
